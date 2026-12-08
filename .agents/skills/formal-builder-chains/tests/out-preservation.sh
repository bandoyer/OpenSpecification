#!/usr/bin/env bash
# Guards caller-supplied --out directories for formal-builder-chains:
# 1. Static check: forbids shutil.rmtree in scripts/regressions.py and rm -rf outside "$tmp" in scripts/check.
# 2. Runtime sentinel probe: plants unrelated files inside --out/statechart-* and verifies they survive
#    `scripts/check regressions --out` while generated chart.mmd and report.md are published.
# Usage: out-preservation.sh [<skill-dir>]
set -uo pipefail

HERE=$(cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")" && pwd)
SKILL_DIR=${1:-$HERE/..}
SKILL_DIR=$(cd "$SKILL_DIR" && pwd)
DIAGNOSTICS_ROOT=${FORMAL_BUILDER_CHAINS_DIAGNOSTICS:-$HOME/.cache/formal-builder-chains-diagnostics}
DIAGNOSTICS_MARKER=.formal-builder-chains-diagnostics

TMP_OUT=$(mktemp -d "${TMPDIR:-/tmp}/formal-builder-chains-out-guard.XXXXXX")
trap 'rm -rf -- "$TMP_OUT"' EXIT

failed=0
pass() { echo "ok: $1"; }
fail() { echo "FAIL: $1"; failed=1; }

retain_failure_diagnostics() {
    local exit_code=$1 log=$2 cmd=$3 out_dir marker java_out spec_hashes
    if [[ -L $DIAGNOSTICS_ROOT ]] || { [[ -e $DIAGNOSTICS_ROOT ]] && [[ ! -d $DIAGNOSTICS_ROOT || ! -O $DIAGNOSTICS_ROOT ]]; }; then
        echo "formal-builder-chains: warning: cannot retain failure diagnostics in $DIAGNOSTICS_ROOT (not a folder this user owns)" >&2
        return 0
    fi
    if [[ ! -e $DIAGNOSTICS_ROOT ]]; then
        mkdir -p -m 700 "$DIAGNOSTICS_ROOT"
    fi
    while IFS= read -r -d '' marker; do
        rm -rf -- "$(dirname "$marker")" >/dev/null 2>&1 || true
    done < <(find "$DIAGNOSTICS_ROOT" -mindepth 2 -maxdepth 2 -name "$DIAGNOSTICS_MARKER" -mtime +7 -print0 2>/dev/null)
    out_dir=$(mktemp -d "$DIAGNOSTICS_ROOT/out-preservation-$(date -u +%Y%m%dT%H%M%SZ).XXXXXX")
    printf '%s\n' "out-preservation" > "$out_dir/$DIAGNOSTICS_MARKER"
    [[ ! -f $log ]] || cp -- "$log" "$out_dir/$(basename "$log")"

    if command -v java >/dev/null 2>&1; then
        java_out=$(java -version 2>&1 || true)
    else
        java_out="java not found on PATH"
    fi

    spec_hashes=$(
        find "$SKILL_DIR/spec" -maxdepth 2 -type f \( -name '*.tla' -o -name '*.cfg' \) -print0 2>/dev/null \
            | LC_ALL=C sort -z \
            | xargs -0 -r sha256sum 2>/dev/null || true
    )

    {
        printf 'timestamp_utc: %s\n' "$(date -u +%Y-%m-%dT%H:%M:%SZ)"
        printf 'command: %s\n' "$cmd"
        printf 'exit_code: %s\n' "$exit_code"
        printf 'skill_dir: %s\n' "$SKILL_DIR"
        printf 'java_version:\n'
        while IFS= read -r line; do
            printf '  %s\n' "$line"
        done <<< "$java_out"
        printf 'model_and_config_hashes:\n'
        if [[ -n "$spec_hashes" ]]; then
            while IFS= read -r line; do
                printf '  %s\n' "$line"
            done <<< "$spec_hashes"
        else
            printf '  (none found)\n'
        fi
    } > "$out_dir/metadata.txt"

    echo "formal-builder-chains: retained failure diagnostics in $out_dir" >&2
}

# 1. Static check: forbid recursive deletion calls in formal scripts
if python3 - "$SKILL_DIR/scripts/regressions.py" <<'PY'
import ast, sys
from pathlib import Path

path = Path(sys.argv[1])
tree = ast.parse(path.read_text(encoding="utf-8"), filename=str(path))
hits = []
for node in ast.walk(tree):
    if isinstance(node, ast.Call):
        fn = node.func
        if isinstance(fn, ast.Attribute) and fn.attr == "rmtree":
            hits.append(node.lineno)
        elif isinstance(fn, ast.Name) and fn.id == "rmtree":
            hits.append(node.lineno)
if hits:
    print(f"rmtree call(s) at line(s): {hits}", file=sys.stderr)
    sys.exit(1)
PY
then
    pass "static-no-rmtree-regressions"
else
    fail "static-no-rmtree-regressions"
fi

bad_rm=$(grep -nE 'rm[[:space:]]+-[a-zA-Z]*r' "$SKILL_DIR/scripts/check" | grep -vE 'trap .rm -rf -- "\$tmp". EXIT' || true)
if [[ -z "$bad_rm" ]]; then
    pass "static-no-unscoped-rm-check"
else
    echo "$bad_rm" >&2
    fail "static-no-unscoped-rm-check"
fi

# 2. Runtime sentinel-file preservation probe
dirs=("statechart-full")
if [[ -f "$SKILL_DIR/spec/ResultOrderChains.tla" ]]; then
    dirs+=("statechart-result-full")
fi

for sub in "${dirs[@]}"; do
    mkdir -p "$TMP_OUT/$sub/nested"
    printf '%s\n' "Manual review observations ($sub)" > "$TMP_OUT/$sub/review-notes.md"
    printf '%s\n' "Nested note ($sub)" > "$TMP_OUT/$sub/nested/keep.txt"
done

reg_log="$TMP_OUT/regressions.log"
reg_cmd="\"$SKILL_DIR/scripts/check\" regressions --out \"$TMP_OUT\""
if "$SKILL_DIR/scripts/check" regressions --out "$TMP_OUT" > "$reg_log" 2>&1; then
    pass "regressions-out-exit-0"
else
    reg_rc=$?
    retain_failure_diagnostics "$reg_rc" "$reg_log" "$reg_cmd"
    tail -n 20 "$reg_log" >&2
    fail "regressions-out-exit-0 (exit $reg_rc)"
fi

for sub in "${dirs[@]}"; do
    note="$TMP_OUT/$sub/review-notes.md"
    nested="$TMP_OUT/$sub/nested/keep.txt"
    if [[ -f "$note" ]] && [[ "$(cat "$note")" == "Manual review observations ($sub)" ]]; then
        pass "sentinel-preserved-$sub"
    else
        fail "sentinel-preserved-$sub (missing or altered: $note)"
    fi
    if [[ -f "$nested" ]] && [[ "$(cat "$nested")" == "Nested note ($sub)" ]]; then
        pass "nested-sentinel-preserved-$sub"
    else
        fail "nested-sentinel-preserved-$sub (missing or altered: $nested)"
    fi
    if [[ -s "$TMP_OUT/$sub/chart.mmd" ]] && [[ -s "$TMP_OUT/$sub/report.md" ]]; then
        pass "generated-artifacts-written-$sub"
    else
        fail "generated-artifacts-written-$sub"
    fi
done

if [[ "$failed" -ne 0 ]]; then
    echo "FAILED: formal-builder-chains --out preservation guard failed." >&2
    exit 1
fi
echo "PASSED: formal-builder-chains --out preservation guard passed."
