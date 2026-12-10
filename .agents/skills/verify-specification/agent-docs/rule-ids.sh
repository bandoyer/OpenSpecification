#!/usr/bin/env bash
# Verifies that every OSPEC diagnostic ID declared in src/OpenSpecification.Analyzers/Descriptors.cs
# appears outside range phrases (e.g. "OSPEC001 to OSPEC007" or "OSPEC001-OSPEC007") in:
#   - readme-nuget.md
#   - skills/openspecification/SKILL.md
#   - docs/usage/analyzers.md
#   - .agents/skills/verify-specification/agent-docs/efcore/PitfallProbes.cs
#
# Usage: rule-ids.sh [--root <repo>]
set -euo pipefail

HERE=$(cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")" && pwd)
ROOT=$(cd "$HERE/../../../.." && pwd)

while [[ $# -gt 0 ]]; do
  case "$1" in
    --root)
      [[ $# -ge 2 && -n $2 ]] || { echo "error: --root requires a directory" >&2; exit 2; }
      ROOT=$2
      shift 2
      ;;
    -h|--help)
      echo "Usage: rule-ids.sh [--root <repo>]"
      exit 0
      ;;
    *)
      echo "error: unknown argument: $1" >&2
      exit 2
      ;;
  esac
done

python3 - "$ROOT" <<'PY'
import pathlib
import re
import sys

root = pathlib.Path(sys.argv[1]).resolve()
descriptors_path = root / "src" / "OpenSpecification.Analyzers" / "Descriptors.cs"
if not descriptors_path.is_file():
    print(f"FAIL: missing {descriptors_path}", file=sys.stderr)
    sys.exit(1)

descriptors_text = descriptors_path.read_text(encoding="utf-8")
rule_ids = sorted(set(re.findall(r'\bCreate\s*\(\s*"(OSPEC\d+)"', descriptors_text)))
if not rule_ids:
    print(f"FAIL: no OSPEC rule IDs found in {descriptors_path}", file=sys.stderr)
    sys.exit(1)

# Strip range phrases such as "OSPEC001 to OSPEC007", "OSPEC001-OSPEC007", "`OSPEC001`–`OSPEC007`",
# or "OSPEC001—OSPEC007" so only individual rule entries count.
range_re = re.compile(
    r"`?\bOSPEC\d+\b`?(?:\s+to\s+|\s*[-–—]\s*)`?\bOSPEC\d+\b`?"
)

targets = [
    "readme-nuget.md",
    "skills/openspecification/SKILL.md",
    "docs/usage/analyzers.md",
    ".agents/skills/verify-specification/agent-docs/efcore/PitfallProbes.cs",
]

failures: list[str] = []
for rel in targets:
    path = root / rel
    if not path.is_file():
        failures.append(f"{rel}: file missing")
        continue
    cleaned = range_re.sub("", path.read_text(encoding="utf-8"))
    for rule_id in rule_ids:
        if not re.search(rf"\b{re.escape(rule_id)}\b", cleaned):
            failures.append(f"{rel}: missing rule entry for {rule_id}")

if failures:
    for item in failures:
        print(f"FAIL: {item}", file=sys.stderr)
    sys.exit(1)

print(
    f"ok: all {len(rule_ids)} analyzer rule IDs ({', '.join(rule_ids)}) "
    f"covered across {len(targets)} agent-docs/analyzer files"
)
PY
