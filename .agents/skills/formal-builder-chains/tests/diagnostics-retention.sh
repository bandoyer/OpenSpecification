#!/usr/bin/env bash
# Proves that out-preservation.sh retains complete failure diagnostics (complete stdout/stderr, command, exit code,
# Java version, and model/config hashes) outside temporary/sandbox storage on an injected nonzero TLC failure while
# staying nonzero after cleanup, retains nothing on passing runs, and refuses a symlinked diagnostics root.
# Usage: diagnostics-retention.sh [<out-preservation.sh>]
set -uo pipefail

HERE=$(cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")" && pwd)
GUARD=${1:-$HERE/out-preservation.sh}

WORK=$(mktemp -d "${TMPDIR:-/tmp}/formal-diag-test.XXXXXX")
DIAG_ROOT=$(mktemp -d /tmp/formal-builder-chains-diag-test-out.XXXXXX)
DECOY=$(mktemp -d /tmp/formal-builder-chains-diag-test-decoy.XXXXXX)
LINK_ROOT=$(mktemp -u /tmp/formal-builder-chains-diag-test-link.XXXXXX)
ln -s "$DECOY" "$LINK_ROOT"
trap 'rm -rf -- "$WORK" "$DIAG_ROOT" "$DECOY" "$LINK_ROOT"' EXIT

failed=0
pass() { echo "ok: $1"; }
fail() { echo "FAIL: $1"; failed=1; }

# Build a minimal fake skill directory with deterministic spec files and a stub scripts/check.
FAKE_SKILL="$WORK/skill"
mkdir -p "$FAKE_SKILL/scripts" "$FAKE_SKILL/spec"

cat > "$FAKE_SKILL/scripts/regressions.py" <<'PY'
# Minimal clean regressions stub for static-no-rmtree check.
print("ok")
PY

cat > "$FAKE_SKILL/spec/BuilderChains.tla" <<'TLA'
---- MODULE BuilderChains ----
====
TLA
cat > "$FAKE_SKILL/spec/BuilderChains.cfg" <<'CFG'
SPECIFICATION Spec
CFG
cat > "$FAKE_SKILL/spec/ResultOrderChains.tla" <<'TLA'
---- MODULE ResultOrderChains ----
====
TLA
cat > "$FAKE_SKILL/spec/ResultOrderChains.cfg" <<'CFG'
SPECIFICATION Spec
CFG

cat > "$FAKE_SKILL/scripts/check" <<'SH'
#!/usr/bin/env bash
set -euo pipefail
out=""
while [[ $# -gt 0 ]]; do
    if [[ "$1" == "--out" && $# -ge 2 ]]; then
        out="$2"
        shift 2
    else
        shift
    fi
done
if [[ "${STUB_TLC_FAIL:-0}" -ne 0 ]]; then
    echo "EARLY-CONTEXT-LINE-01: TLC2 Version 2.18 (injected failure test)"
    echo "EARLY-CONTEXT-LINE-02: Parsing file BuilderChains.tla" >&2
    for i in $(seq 3 30); do
        printf 'TRACE-LINE-%02d: filler line to push early context past tail -n 20\n' "$i"
    done
    echo "TLC-FINAL-ERROR: ERROR_SPEC_PARSE (injected exit ${STUB_TLC_FAIL})" >&2
    exit "${STUB_TLC_FAIL}"
fi
for sub in statechart-full statechart-result-full; do
    mkdir -p "$out/$sub"
    printf 'stateDiagram-v2\n' > "$out/$sub/chart.mmd"
    printf '# ok\n' > "$out/$sub/report.md"
done
echo "stub regressions passed"
SH
chmod +x "$FAKE_SKILL/scripts/check"

expected_builder_tla_hash=$(sha256sum "$FAKE_SKILL/spec/BuilderChains.tla" | awk '{print $1}')
expected_result_cfg_hash=$(sha256sum "$FAKE_SKILL/spec/ResultOrderChains.cfg" | awk '{print $1}')

# 1. Passing run retains nothing in FORMAL_BUILDER_CHAINS_DIAGNOSTICS.
pass_out=$(FORMAL_BUILDER_CHAINS_DIAGNOSTICS="$DIAG_ROOT" STUB_TLC_FAIL=0 "$GUARD" "$FAKE_SKILL" 2>&1) && pass_rc=0 || pass_rc=$?
leftover=$(find "$DIAG_ROOT" -mindepth 1 -maxdepth 1)
if [[ $pass_rc -eq 0 && -z "$leftover" && "$pass_out" != *"retained failure diagnostics"* ]]; then
    pass "passing-run-retains-nothing"
else
    fail "passing-run-retains-nothing (exit=$pass_rc, leftover='$leftover')"
fi

# 2. Injected nonzero TLC failure (exit 150) stays nonzero after cleanup and retains complete diagnostics outside TMPDIR.
fail_tmp="$WORK/inner-tmp"
mkdir -p "$fail_tmp"
fail_out=$(TMPDIR="$fail_tmp" FORMAL_BUILDER_CHAINS_DIAGNOSTICS="$DIAG_ROOT" STUB_TLC_FAIL=150 "$GUARD" "$FAKE_SKILL" 2>&1) && fail_rc=0 || fail_rc=$?
rm -rf -- "$fail_tmp"

retained=$(sed -nE 's/^formal-builder-chains: retained failure diagnostics in (.*)$/\1/p' <<< "$fail_out" | tail -n 1)
if [[ $fail_rc -ne 0 ]]; then
    pass "injected-tlc-failure-exits-nonzero (exit=$fail_rc)"
else
    fail "injected-tlc-failure-exits-nonzero (unexpected exit 0)"
fi

if [[ -n "$retained" && "$retained" == "$DIAG_ROOT"/* && -d "$retained" ]]; then
    pass "retained-path-printed-and-survives-cleanup"
else
    fail "retained-path-printed-and-survives-cleanup (retained='$retained', out='${fail_out//$'\n'/ | }')"
fi

if [[ -n "$retained" && -f "$retained/regressions.log" ]] \
    && grep -q "EARLY-CONTEXT-LINE-01" "$retained/regressions.log" \
    && grep -q "EARLY-CONTEXT-LINE-02" "$retained/regressions.log" \
    && grep -q "TLC-FINAL-ERROR: ERROR_SPEC_PARSE (injected exit 150)" "$retained/regressions.log"; then
    pass "retained-complete-stdout-stderr"
else
    fail "retained-complete-stdout-stderr (missing or truncated regressions.log)"
fi

if [[ -n "$retained" && -f "$retained/metadata.txt" ]] \
    && grep -q "^command: " "$retained/metadata.txt" \
    && grep -q "^exit_code: 150$" "$retained/metadata.txt" \
    && grep -q "^java_version:" "$retained/metadata.txt" \
    && grep -q "$expected_builder_tla_hash" "$retained/metadata.txt" \
    && grep -q "$expected_result_cfg_hash" "$retained/metadata.txt"; then
    pass "retained-metadata-command-exit-java-hashes"
else
    fail "retained-metadata-command-exit-java-hashes (missing required fields in metadata.txt)"
fi

# 3. Symlink guard: FORMAL_BUILDER_CHAINS_DIAGNOSTICS pointing to a symlink refuses to write through it and keeps exit nonzero.
sym_out=$(FORMAL_BUILDER_CHAINS_DIAGNOSTICS="$LINK_ROOT" STUB_TLC_FAIL=150 "$GUARD" "$FAKE_SKILL" 2>&1) && sym_rc=0 || sym_rc=$?
decoy_entries=$(find "$DECOY" -mindepth 1 -maxdepth 1)
if [[ $sym_rc -ne 0 && -z "$decoy_entries" && "$sym_out" == *"cannot retain failure diagnostics"* ]]; then
    pass "symlink-diagnostics-root-refused"
else
    fail "symlink-diagnostics-root-refused (exit=$sym_rc, decoy='$decoy_entries', out='${sym_out//$'\n'/ | }')"
fi

if [[ "$failed" -ne 0 ]]; then
    echo "FAILED: formal-builder-chains diagnostics retention test failed." >&2
    exit 1
fi
echo "PASSED: formal-builder-chains diagnostics retention test passed."
