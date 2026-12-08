#!/usr/bin/env bash
# Auto-discovers every */compile-fail/*.cs negative fixture under verify-specification, builds each in an
# isolated consumer via bin/verify, and verifies that:
#   1. every fixture declares // ACCEPT-CODES: CSxxxx, ... beside its cases and has >= 1 marked line;
#   2. verify build exits non-zero;
#   3. every marked line (trailing // TAG on a non-comment line) emits at least one accepted CS error;
#   4. no unmarked line in the fixture and no other consumer file emits a compiler error.
# Runs automatically via tests/check.sh. Needs a .NET SDK and python3, no SQL Server.
# Usage: compile-fail.sh [--ref <git-ref>] [--fixture <pattern>] [--framework <tfm>] [--source-dir <dir>] [--helper <verify>]
set -uo pipefail

HERE=$(cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")" && pwd)
SKILL_DIR=$(cd "$HERE/.." && pwd)
V="$SKILL_DIR/bin/verify"
SOURCE_DIR="$SKILL_DIR"
REF="HEAD"
FILTER=""
FRAMEWORK=""

while [[ $# -gt 0 ]]; do
    case "$1" in
        --ref) [[ $# -ge 2 ]] || { echo "error: --ref requires a git ref" >&2; exit 2; }; REF=$2; shift 2 ;;
        --fixture) [[ $# -ge 2 ]] || { echo "error: --fixture requires a name or path substring" >&2; exit 2; }; FILTER=$2; shift 2 ;;
        --framework) [[ $# -ge 2 ]] || { echo "error: --framework requires a TFM" >&2; exit 2; }; FRAMEWORK=$2; shift 2 ;;
        --source-dir) [[ $# -ge 2 ]] || { echo "error: --source-dir requires a path" >&2; exit 2; }; SOURCE_DIR=$2; shift 2 ;;
        --helper) [[ $# -ge 2 ]] || { echo "error: --helper requires a path" >&2; exit 2; }; V=$2; shift 2 ;;
        -h|--help)
            echo "Usage: compile-fail.sh [--ref <git-ref>] [--fixture <pattern>] [--framework <tfm>] [--source-dir <dir>] [--helper <verify>]"
            exit 0
            ;;
        *)
            V=$1
            shift
            ;;
    esac
done

[[ -d $SOURCE_DIR ]] || { echo "FAIL: source dir not found: $SOURCE_DIR" >&2; exit 1; }
command -v python3 >/dev/null || { echo "FAIL: python3 not found" >&2; exit 1; }

SCRATCH=$(mktemp -d /tmp/verify-specification-compile-fail.XXXXXX)
export VERIFY_SPECIFICATION_SCRATCH=$SCRATCH
export VERIFY_SPECIFICATION_DIAGNOSTICS="$SCRATCH/diagnostics"
trap 'rm -rf -- "$SCRATCH"' EXIT

mapfile -t FIXTURES < <(find "$SOURCE_DIR" -mindepth 3 -maxdepth 3 -path '*/compile-fail/*.cs' -type f | sort)

if [[ ${#FIXTURES[@]} -eq 0 ]]; then
    echo "FAIL: no */compile-fail/*.cs fixtures found under $SOURCE_DIR" >&2
    exit 1
fi

SELECTED=()
for f in "${FIXTURES[@]}"; do
    rel=${f#"$SOURCE_DIR"/}
    if [[ -z $FILTER || $rel == *"$FILTER"* ]]; then
        SELECTED+=("$f")
    fi
done

if [[ ${#SELECTED[@]} -eq 0 ]]; then
    echo "FAIL: no compile-fail fixtures matched filter: $FILTER" >&2
    exit 1
fi

TREE=$("$V" tree "$REF") || { echo "FAIL: verify tree $REF failed" >&2; exit 1; }
if [[ -n $FRAMEWORK ]]; then
    CONSUMER=$("$V" efcore-consumer --framework "$FRAMEWORK" "$TREE" "compile-fail-runner") || { echo "FAIL: efcore-consumer failed" >&2; exit 1; }
else
    CONSUMER=$("$V" efcore-consumer "$TREE" "compile-fail-runner") || { echo "FAIL: efcore-consumer failed" >&2; exit 1; }
fi

SNAP="$SCRATCH/template-snap"
mkdir -p "$SNAP"
cp "$CONSUMER"/*.cs "$SNAP/"

failed=0
for f in "${SELECTED[@]}"; do
    rel=${f#"$SOURCE_DIR"/}
    if ! "$V" replace-sources "$CONSUMER" "$SNAP"/*.cs "$f" >/dev/null; then
        echo "FAIL: $rel: replace-sources failed" >&2
        failed=1
        continue
    fi

    OUT_FILE="$SCRATCH/build.out"
    "$V" build "$CONSUMER" >"$OUT_FILE" 2>&1
    RC=$?

    if ! python3 - "$f" "$rel" "$OUT_FILE" "$RC" <<'PY'
import pathlib, re, sys

fixture_path = pathlib.Path(sys.argv[1])
rel = sys.argv[2]
out_path = pathlib.Path(sys.argv[3])
rc = int(sys.argv[4])

lines = fixture_path.read_text(encoding="utf-8").splitlines()
accept_codes: set[str] = set()
marked: dict[int, str] = {}

accept_re = re.compile(r"^\s*//\s*ACCEPT-CODES:\s*(.+?)\s*$")
marker_re = re.compile(r"//\s*([A-Z][A-Z0-9_]+)\s*$")

for idx, line in enumerate(lines, start=1):
    m_acc = accept_re.match(line)
    if m_acc:
        for tok in re.split(r"[,\s]+", m_acc.group(1)):
            if tok:
                if not re.fullmatch(r"CS\d{4}", tok):
                    print(f"FAIL: {rel}:{idx}: invalid code in ACCEPT-CODES: {tok!r}")
                    sys.exit(1)
                accept_codes.add(tok)
        continue
    stripped = line.lstrip()
    if not stripped or stripped.startswith("//"):
        continue
    m_mark = marker_re.search(line)
    if m_mark:
        marked[idx] = m_mark.group(1)

errors: list[str] = []
if not accept_codes:
    errors.append("missing // ACCEPT-CODES: CSxxxx directive")
if not marked:
    errors.append("no marked lines (trailing // TAG on a code line) found")
if rc == 0:
    errors.append("verify build exited 0 (expected compile failure)")

out_text = out_path.read_text(encoding="utf-8", errors="replace")
diag_re = re.compile(r"(?m)^(?:.*?[/\\])?([^/\\():\s]+\.cs)\((\d+),\d+\):\s*error\s+(CS\d{4}):")
fixture_name = fixture_path.name

by_line: dict[int, set[str]] = {}
other_file_errors: list[str] = []

for m in diag_re.finditer(out_text):
    fname, line_str, code = m.group(1), m.group(2), m.group(3)
    lineno = int(line_str)
    if fname != fixture_name:
        other_file_errors.append(f"{fname}:{lineno}:{code}")
    else:
        by_line.setdefault(lineno, set()).add(code)

if other_file_errors:
    errors.append("errors outside fixture: " + ", ".join(sorted(set(other_file_errors))))

unmarked_errors = sorted(ln for ln in by_line if ln not in marked)
if unmarked_errors:
    detail = ", ".join(f"L{ln}({','.join(sorted(by_line[ln]))})" for ln in unmarked_errors)
    errors.append(f"unexpected errors on unmarked line(s): {detail}")

missing = sorted(ln for ln in marked if ln not in by_line)
if missing:
    detail = ", ".join(f"L{ln}({marked[ln]})" for ln in missing)
    errors.append(f"marked line(s) without compiler error: {detail}")

if accept_codes:
    bad_codes = []
    for ln in sorted(marked):
        codes = by_line.get(ln, set())
        if codes and not (codes & accept_codes):
            bad_codes.append(f"L{ln}({marked[ln]}): got {','.join(sorted(codes))}")
    if bad_codes:
        errors.append(
            f"unaccepted code(s) (expected one of {','.join(sorted(accept_codes))}): "
            + "; ".join(bad_codes)
        )

if errors:
    print(f"FAIL: {rel}: " + " | ".join(errors))
    sys.exit(1)

observed = sorted({c for cs in by_line.values() for c in cs})
print(f"ok: {rel} ({len(marked)}/{len(marked)} marked lines rejected: {', '.join(observed)})")
PY
    then
        failed=1
    fi
done

exit "$failed"
