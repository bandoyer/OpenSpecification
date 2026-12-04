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

TMP_OUT=$(mktemp -d "${TMPDIR:-/tmp}/formal-builder-chains-out-guard.XXXXXX")
trap 'rm -rf -- "$TMP_OUT"' EXIT

failed=0
pass() { echo "ok: $1"; }
fail() { echo "FAIL: $1"; failed=1; }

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
if "$SKILL_DIR/scripts/check" regressions --out "$TMP_OUT" > "$reg_log" 2>&1; then
    pass "regressions-out-exit-0"
else
    tail -n 20 "$reg_log" >&2
    fail "regressions-out-exit-0"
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
