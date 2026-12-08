#!/usr/bin/env bash
# Checks that `verify` build commands (`build`, `warnings`, `pack`, and `run`'s build phase) disable MSBuild node reuse
# and build servers, set MSBUILDDEBUGPATH, and retain both the complete build log and any MSBuild failure files outside
# disposable scratch/sandbox storage on failure, while leaving no diagnostics behind on passing builds. The [pr] suite
# in skillflow.toml runs it.
# Usage: diagnostics.sh [<helper>], where the helper defaults to ../bin/verify; exits 1 on a failure.
set -uo pipefail

HERE=$(cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")" && pwd)
V=${1:-$HERE/../bin/verify}
SCRATCH=$(mktemp -d /tmp/verify-specification-diag-scratch.XXXXXX)
DIAG_ROOT=$(mktemp -d /tmp/verify-specification-diag-out.XXXXXX)
STANDIN=$(mktemp -d /tmp/verify-specification-diag-standin.XXXXXX)
DECOY=$(mktemp -d /tmp/verify-specification-diag-decoy.XXXXXX)
LINK_ROOT=$(mktemp -u /tmp/verify-specification-diag-link.XXXXXX)
ln -s "$DECOY" "$LINK_ROOT"
export VERIFY_SPECIFICATION_SCRATCH=$SCRATCH
export VERIFY_SPECIFICATION_DIAGNOSTICS=$DIAG_ROOT
trap 'rm -rf -- "$SCRATCH" "$DIAG_ROOT" "$STANDIN" "$DECOY" "$LINK_ROOT"' EXIT

failed=0
pass() { echo "ok: $1"; }
fail() { echo "FAIL: $1"; failed=1; }

# Stand-in dotnet: requires MSBUILDDEBUGPATH to be set to an existing writable folder and requires worker isolation
# (MSBUILDDISABLENODEREUSE=1, DOTNET_CLI_USE_MSBUILD_SERVER=0, UseSharedCompilation=false, --disable-build-servers, and
# -p:UseSharedCompilation=false). When STANDIN_FAIL=1, writes a simulated MSBuild failure file into MSBUILDDEBUGPATH,
# prints a multi-line MSB4166 build log (including non-error context lines), and exits 1. Otherwise exits 0.
cat > "$STANDIN/dotnet" <<'EOF'
#!/usr/bin/env bash
set -eu
if [[ -z ${MSBUILDDEBUGPATH:-} || ! -d $MSBUILDDEBUGPATH ]]; then
    echo "stand-in dotnet: MSBUILDDEBUGPATH unset or missing: '${MSBUILDDEBUGPATH:-}'" >&2
    exit 99
fi
if [[ ${MSBUILDDISABLENODEREUSE:-} != 1 || ${DOTNET_CLI_USE_MSBUILD_SERVER:-} != 0 || ${UseSharedCompilation:-} != false ]]; then
    echo "stand-in dotnet: missing worker isolation env (MSBUILDDISABLENODEREUSE='${MSBUILDDISABLENODEREUSE:-}' DOTNET_CLI_USE_MSBUILD_SERVER='${DOTNET_CLI_USE_MSBUILD_SERVER:-}' UseSharedCompilation='${UseSharedCompilation:-}')" >&2
    exit 98
fi
has_disable_servers=0
has_no_shared_comp=0
for arg in "$@"; do
    [[ $arg == --disable-build-servers ]] && has_disable_servers=1
    [[ $arg == -p:UseSharedCompilation=false ]] && has_no_shared_comp=1
done
if [[ $has_disable_servers -ne 1 || $has_no_shared_comp -ne 1 ]]; then
    echo "stand-in dotnet: missing --disable-build-servers or -p:UseSharedCompilation=false in args: $*" >&2
    exit 98
fi
cmd=${1:-unknown}
if [[ ${STANDIN_FAIL:-0} -eq 1 ]]; then
    failure_file="$MSBUILDDEBUGPATH/MSBuild_pid-4242_fake.failure.txt"
    printf 'UNHANDLED EXCEPTIONS FROM PROCESS 4242:\nSimulated worker crash during %s\n' "$cmd" > "$failure_file"
    cat <<LOG
  Determining projects to restore...
  Non-error context line that must survive in the complete build log ($cmd).
MSBUILD : error MSB4166: Child node "2" exited prematurely. Shutting down. Diagnostic information may be found in files in "$MSBUILDDEBUGPATH" and will be named MSBuild_*.failure.txt.
LOG
    exit 1
fi
if [[ $cmd == pack ]]; then
    shift
    while [[ $# -gt 0 ]]; do
        if [[ $1 == -o && $# -ge 2 ]]; then
            mkdir -p "$2"
            shift 2
        else
            shift
        fi
    done
fi
echo "stand-in dotnet $cmd ok (MSBUILDDEBUGPATH=$MSBUILDDEBUGPATH)"
EOF
chmod +x "$STANDIN/dotnet"

TREE=$("$V" tree HEAD) || { echo "FAIL: verify tree HEAD"; exit 1; }
CONSUMER=$("$V" efcore-consumer "$TREE" diag-consumer) || { echo "FAIL: verify efcore-consumer"; exit 1; }
L=$("$V" library "$TREE") || { echo "FAIL: verify library"; exit 1; }
WARNINGS_PROJECT="$TREE/src/$L.EntityFrameworkCore/$L.EntityFrameworkCore.csproj"

# 1. Passing builds must set MSBUILDDEBUGPATH (enforced by stand-in) and retain nothing in DIAG_ROOT.
for case_name in build warnings pack; do
    case $case_name in
        build) out=$(PATH=$STANDIN:$PATH STANDIN_FAIL=0 "$V" build "$CONSUMER" 2>&1) && status=0 || status=$? ;;
        warnings) out=$(PATH=$STANDIN:$PATH STANDIN_FAIL=0 "$V" warnings "$WARNINGS_PROJECT" 2>&1) && status=0 || status=$? ;;
        pack) out=$(PATH=$STANDIN:$PATH STANDIN_FAIL=0 "$V" pack "$TREE" 2>&1) && status=0 || status=$? ;;
    esac
    leftover=$(find "$DIAG_ROOT" -mindepth 1 -maxdepth 1)
    if [[ $status -eq 0 && -z $leftover && $out != *"retained build diagnostics"* ]]; then
        pass "passing $case_name disables build servers, sets MSBUILDDEBUGPATH, and retains no diagnostics"
    else
        fail "passing $case_name: exit $status, leftover='$leftover', output='${out//$'\n'/ | }'"
    fi
done

# Helper: runs a failing verify command, extracts the retained diagnostics directory from stderr, deletes the
# scratch consumer/tree artifacts, and verifies both the complete log and the MSBuild failure file survive.
check_retained_failure() {
    local label=$1 expected_log=$2 out status retained
    shift 2
    out=$(PATH=$STANDIN:$PATH STANDIN_FAIL=1 "$@" 2>&1) && status=0 || status=$?
    retained=$(sed -nE 's/^verify: retained build diagnostics in (.*)$/\1/p' <<< "$out" | tail -1)
    if [[ $status -eq 0 ]]; then
        fail "$label unexpectedly exited 0"
        return
    fi
    if [[ -z $retained || $retained != "$DIAG_ROOT"/* ]]; then
        fail "$label did not print retained diagnostics path under $DIAG_ROOT: ${out//$'\n'/ | }"
        return
    fi
    if [[ ! -f $retained/$expected_log ]]; then
        fail "$label missing retained log $retained/$expected_log"
        return
    fi
    if ! grep -q "Non-error context line that must survive" "$retained/$expected_log" \
        || ! grep -q "error MSB4166" "$retained/$expected_log"; then
        fail "$label retained log $retained/$expected_log is incomplete"
        return
    fi
    if [[ ! -f $retained/msbuild-debug/MSBuild_pid-4242_fake.failure.txt ]] \
        || ! grep -q "Simulated worker crash" "$retained/msbuild-debug/MSBuild_pid-4242_fake.failure.txt"; then
        fail "$label missing or invalid retained MSBuild failure file in $retained/msbuild-debug"
        return
    fi
    pass "$label retained complete $expected_log and MSBuild failure file in $retained"
    RETAINED_PATHS+=("$retained")
}

RETAINED_PATHS=()
check_retained_failure "failing build" "build.log" "$V" build "$CONSUMER"
check_retained_failure "failing run build phase" "run-build.log" "$V" run "$CONSUMER"
check_retained_failure "failing warnings" "warnings-$L.EntityFrameworkCore.log" "$V" warnings "$WARNINGS_PROJECT"
check_retained_failure "failing pack" "pack.log" "$V" pack "$TREE"

# 2. Verify all retained diagnostics survive full scratch cleanup (simulating verify cleanup and probes.sh EXIT trap).
"$V" cleanup >/dev/null
rm -rf -- "$SCRATCH"
still_present=1
for path in "${RETAINED_PATHS[@]}"; do
    if [[ ! -d $path || ! -f $path/msbuild-debug/MSBuild_pid-4242_fake.failure.txt ]]; then
        fail "retained diagnostics disappeared after cleanup: $path"
        still_present=0
    fi
done
if [[ $still_present -eq 1 && ${#RETAINED_PATHS[@]} -eq 4 ]]; then
    pass "all 4 retained diagnostic folders survive verify cleanup and scratch deletion"
fi

# 3. Symlink guard: VERIFY_SPECIFICATION_DIAGNOSTICS pointing to a symlink refuses to write through it without
# masking the build's own non-zero exit code.
SCRATCH=$(mktemp -d /tmp/verify-specification-diag-scratch2.XXXXXX)
export VERIFY_SPECIFICATION_SCRATCH=$SCRATCH
TREE2=$("$V" tree HEAD)
CONSUMER2=$("$V" efcore-consumer "$TREE2" diag-symlink)
out=$(PATH=$STANDIN:$PATH STANDIN_FAIL=1 VERIFY_SPECIFICATION_DIAGNOSTICS=$LINK_ROOT "$V" build "$CONSUMER2" 2>&1) && status=0 || status=$?
decoy_entries=$(find "$DECOY" -mindepth 1 -maxdepth 1)
if [[ $status -eq 1 && -z $decoy_entries && $out == *"cannot retain build diagnostics"* ]]; then
    pass "symlink VERIFY_SPECIFICATION_DIAGNOSTICS refuses to write through link and preserves exit code"
else
    fail "symlink guard: exit $status, decoy='$decoy_entries', output='${out//$'\n'/ | }'"
fi

exit $failed
