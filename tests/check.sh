#!/usr/bin/env bash
# Runs the local verification suite (Release build across all target frameworks, net10.0 and net11.0 tests plus
# net10.0 EF Core floor tests under the shared spec-sql lock, package-contents and v12.* internals-compat checks,
# llms-full drift and regression checks, and skill helper tests). Pass
# --filter <expr> [--framework <tfm>] [target ...] to run filtered tests on uncommitted work without re-typing the
# connection string or lock command.
set -euo pipefail

root=$(cd "$(dirname "$0")/.." && pwd)
lock="$HOME/.cache/specification-spec-sql.lock"
mkdir -p "$(dirname "$lock")"

export SPECIFICATION_TEST_SQL_SERVER="${SPECIFICATION_TEST_SQL_SERVER:-Server=localhost,1433;User Id=sa;Password=P@ssW0rd!;TrustServerCertificate=True}"
# Keep MSBuild workers and compiler servers owned by each invocation (prevents cross-namespace node reuse / MSB4166).
export MSBUILDDISABLENODEREUSE=1
export DOTNET_CLI_USE_MSBUILD_SERVER=0
export UseSharedCompilation=false

usage() {
  cat <<'EOF'
Usage:
  tests/check.sh                                               Run full Release build, net10.0 & net11.0 suites, package/docs checks, and skill tests
  tests/check.sh --filter <expr> [--framework <tfm>] [target...] Run filtered tests under the spec-sql lock (default: net11.0, ci.slnf)
EOF
}

filter=""
framework="net11.0"
targets=()
while [[ $# -gt 0 ]]; do
  case "$1" in
    -h|--help)
      usage
      exit 0
      ;;
    -f|--filter)
      if [[ $# -lt 2 || -z $2 ]]; then
        echo "error: --filter requires an expression" >&2
        exit 2
      fi
      filter="$2"
      shift 2
      ;;
    --framework)
      if [[ $# -lt 2 || -z $2 ]]; then
        echo "error: --framework requires a target framework (e.g. net10.0 or net11.0)" >&2
        exit 2
      fi
      framework="$2"
      shift 2
      ;;
    --)
      shift
      targets+=("$@")
      break
      ;;
    -*)
      echo "error: unknown option: $1" >&2
      usage >&2
      exit 2
      ;;
    *)
      targets+=("$1")
      shift
      ;;
  esac
done

if [[ -n $filter ]]; then
  if [[ ${#targets[@]} -eq 0 ]]; then
    targets=("$root/ci.slnf")
  fi
  for target in "${targets[@]}"; do
    echo "=== dotnet test $target --framework $framework --filter $filter"
    flock --close "$lock" dotnet test "$target" --disable-build-servers -p:UseSharedCompilation=false --framework "$framework" --filter "$filter"
  done
  exit 0
fi

if [[ ${#targets[@]} -gt 0 ]]; then
  echo "error: unexpected positional arguments without --filter: ${targets[*]}" >&2
  usage >&2
  exit 2
fi

echo "=== dotnet build ci.slnf --configuration Release"
dotnet build "$root/ci.slnf" --configuration Release --disable-build-servers -p:UseSharedCompilation=false

for tfm in net10.0 net11.0; do
  echo "=== dotnet test ci.slnf --framework $tfm"
  flock --close "$lock" dotnet test "$root/ci.slnf" --configuration Release --no-build --framework "$tfm"
done

echo "=== dotnet test OpenSpecification.EntityFrameworkCore.Tests --framework net10.0 (EfCoreAtFloor=true)"
floor_tmp=$(mktemp -d "${TMPDIR:-/tmp}/efcore-floor.XXXXXX")
trap 'rm -rf -- "$floor_tmp"' EXIT
dotnet build "$root/tests/OpenSpecification.EntityFrameworkCore.Tests/OpenSpecification.EntityFrameworkCore.Tests.csproj" \
  --configuration Release --framework net10.0 --disable-build-servers -p:UseSharedCompilation=false \
  -p:EfCoreAtFloor=true -p:UseArtifactsOutput=true -p:ArtifactsPath="$floor_tmp"
flock --close "$lock" dotnet test "$root/tests/OpenSpecification.EntityFrameworkCore.Tests/OpenSpecification.EntityFrameworkCore.Tests.csproj" \
  --configuration Release --no-build --framework net10.0 \
  -p:EfCoreAtFloor=true -p:UseArtifactsOutput=true -p:ArtifactsPath="$floor_tmp"
rm -rf -- "$floor_tmp"
trap - EXIT

echo "=== tests/package-contents.sh"
"$root/tests/package-contents.sh"

echo "=== tests/internals-compat.sh"
"$root/tests/internals-compat.sh"

echo "=== tests/spec-sql-lock.sh"
"$root/tests/spec-sql-lock.sh"

echo "=== scripts/generate-llms-full.py --check"
python3 "$root/scripts/generate-llms-full.py" --check

echo "=== tests/llms-full.sh"
"$root/tests/llms-full.sh"

echo "=== .agents/skills/verify-specification/agent-docs/rule-ids.sh"
"$root/.agents/skills/verify-specification/agent-docs/rule-ids.sh" --root "$root"

for test in "$root"/.agents/skills/verify-specification/tests/*.sh; do
  echo "=== ${test#"$root"/}"
  "$test"
done

echo "=== .agents/skills/formal-builder-chains/scripts/check regressions"
"$root/.agents/skills/formal-builder-chains/scripts/check" regressions

for test in "$root"/.agents/skills/formal-builder-chains/tests/*.sh; do
  echo "=== ${test#"$root"/}"
  "$test"
done
