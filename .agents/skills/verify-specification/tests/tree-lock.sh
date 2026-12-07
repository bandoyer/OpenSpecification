#!/usr/bin/env bash
# Deterministic test for the per-canonical-tree lock in ../bin/verify:
# 1. Commands that build against the same exported tree (`build`, `warnings`, `pack`, `run`'s build phase,
#    `benchmark`, and `benchmark compare`'s branch tree) serialize on one lock.
# 2. Commands targeting two distinct exported trees run concurrently without blocking each other.
# 3. Surviving descendants spawned by dotnet (such as VBCSCompiler) do not inherit the tree lock fd (`flock --close`).
# The [pr] suite in skillflow.toml runs it.
# Usage: tree-lock.sh [<helper>], where the helper defaults to ../bin/verify; exits 1 on a failure.
set -uo pipefail

HERE=$(cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")" && pwd)
V=${1:-$HERE/../bin/verify}
SCRATCH=$(mktemp -d /tmp/verify-specification-treelock.XXXXXX)
TMP=$(mktemp -d "${TMPDIR:-/tmp}/verify-specification-treelock-tmp.XXXXXX")
export VERIFY_SPECIFICATION_SCRATCH=$SCRATCH
export VERIFY_SPECIFICATION_DIAGNOSTICS=$TMP/diagnostics
PIDS_FILE="$TMP/child-pids"
: > "$PIDS_FILE"

cleanup() {
    while IFS= read -r pid; do
        [[ -n $pid ]] && kill "$pid" 2>/dev/null || true
    done < "$PIDS_FILE"
    rm -rf -- "$SCRATCH" "$TMP"
}
trap cleanup EXIT

failed=0
pass() { echo "ok: $1"; }
fail() { echo "FAIL: $1"; failed=1; }

STANDIN="$TMP/bin"
FAKE_HOME="$TMP/home"
mkdir -p "$STANDIN" "$FAKE_HOME/.cache"

cat > "$STANDIN/dotnet" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
subcmd=${1:-}
mode=${TREE_LOCK_MODE:-pass}

# Only hold/record on build-phase subcommands (pack, build, or benchmark's `run -c Release`; never `run --no-build`).
is_build_phase=0
case $subcmd in
    pack | build) is_build_phase=1 ;;
    run)
        if [[ " $* " != *" --no-build "* ]]; then
            is_build_phase=1
        fi
        ;;
esac

if [[ $is_build_phase -eq 1 ]]; then
    case $mode in
        hold)
            : > "$TREE_LOCK_STARTED"
            waited=0
            while [[ ! -f $TREE_LOCK_RELEASE ]]; do
                sleep 0.05
                waited=$((waited + 1))
                [[ $waited -lt 200 ]] || { echo "stand-in dotnet timed out waiting for release" >&2; exit 98; }
            done
            ;;
        record)
            : > "$TREE_LOCK_ENTERED"
            ;;
        spawn-survivor)
            sleep 30 >/dev/null 2>&1 </dev/null &
            echo "$!" >> "$TREE_LOCK_PIDS"
            ;;
    esac
fi

if [[ $subcmd == pack ]]; then
    shift
    while [[ $# -gt 0 ]]; do
        if [[ $1 == -o && $# -ge 2 ]]; then
            mkdir -p "$2"
            shift 2
        else
            shift
        fi
    done
elif [[ $subcmd == run && $is_build_phase -eq 1 ]]; then
    # Write a minimal BenchmarkDotNet report so `verify benchmark` / `benchmark compare` exits 0.
    artifacts=""
    shift
    while [[ $# -gt 0 ]]; do
        if [[ $1 == --artifacts && $# -ge 2 ]]; then
            artifacts=$2
            shift 2
        else
            shift
        fi
    done
    if [[ -n $artifacts ]]; then
        mkdir -p "$artifacts/results"
        cat > "$artifacts/results/Stub-report-github.md" <<'REPORT'
| Method | Mean | Ratio | RatioSD | Allocated |
|------- |-----:|------:|--------:|----------:|
| MergeBase_NoTracking | 10.0 us | 1.00 | 0.00 | 100 B |
| Branch_NoTracking | 10.0 us | 1.00 | 0.00 | 100 B |
| NoTracking | 10.0 us | 1.00 | 0.00 | 100 B |
REPORT
    fi
fi
echo "stand-in dotnet $subcmd ok"
EOF
chmod +x "$STANDIN/dotnet"

TREE_A=$("$V" tree HEAD) || { echo "FAIL: verify tree HEAD"; exit 1; }
TREE_B=$("$V" tree HEAD~1) || { echo "FAIL: verify tree HEAD~1"; exit 1; }
if [[ $TREE_A == "$TREE_B" ]]; then
    echo "FAIL: HEAD and HEAD~1 resolved to the same tree $TREE_A"
    exit 1
fi

L_A=$("$V" library "$TREE_A") || { echo "FAIL: verify library $TREE_A"; exit 1; }
L_B=$("$V" library "$TREE_B") || { echo "FAIL: verify library $TREE_B"; exit 1; }
PROJ_A="$TREE_A/src/$L_A.EntityFrameworkCore/$L_A.EntityFrameworkCore.csproj"
PROJ_B="$TREE_B/src/$L_B.EntityFrameworkCore/$L_B.EntityFrameworkCore.csproj"
CONSUMER_A=$("$V" efcore-consumer "$TREE_A" treelock-a) || { echo "FAIL: efcore-consumer $TREE_A"; exit 1; }

WORKLOAD="$TMP/workload"
mkdir -p "$WORKLOAD"
cp "$HERE/../benchmark-example/Program.cs" "$HERE/../benchmark-example/base-files" "$WORKLOAD/"

wait_for_file() {
    local file=$1 waited=0
    while [[ ! -f $file ]]; do
        sleep 0.05
        waited=$((waited + 1))
        [[ $waited -lt 100 ]] || return 1
    done
}

# assert_serialized <label> -- <cmd1...> -- <cmd2...>
assert_serialized() {
    local label=$1
    shift
    local -a cmd1=() cmd2=()
    while [[ $# -gt 0 && $1 != -- ]]; do cmd1+=("$1"); shift; done
    shift # skip --
    cmd2=("$@")

    local slug=${label//[^a-zA-Z0-9]/_}
    local started="$TMP/started-$slug" release="$TMP/release-$slug" entered="$TMP/entered-$slug"
    rm -f "$started" "$release" "$entered"

    HOME="$FAKE_HOME" PATH="$STANDIN:$PATH" \
        TREE_LOCK_MODE=hold TREE_LOCK_STARTED="$started" TREE_LOCK_RELEASE="$release" \
        "${cmd1[@]}" >/dev/null 2>&1 &
    local pid1=$!

    if ! wait_for_file "$started"; then
        : > "$release"
        kill "$pid1" 2>/dev/null || true
        wait "$pid1" 2>/dev/null || true
        fail "$label: first command never entered dotnet"
        return
    fi

    HOME="$FAKE_HOME" PATH="$STANDIN:$PATH" \
        TREE_LOCK_MODE=record TREE_LOCK_ENTERED="$entered" \
        "${cmd2[@]}" >/dev/null 2>&1 &
    local pid2=$!

    sleep 0.25
    local overlapped=0
    [[ ! -f $entered ]] || overlapped=1

    : > "$release"
    local s1=0 s2=0
    wait "$pid1" || s1=$?
    wait "$pid2" || s2=$?

    if [[ $overlapped -eq 1 ]]; then
        fail "$label: second command entered dotnet while first still held the tree lock"
    elif [[ $s1 -ne 0 || $s2 -ne 0 ]]; then
        fail "$label: commands exited $s1 and $s2"
    elif [[ ! -f $entered ]]; then
        fail "$label: second command never entered dotnet after release"
    else
        pass "$label"
    fi
}

# 1. Same-tree exclusion across every build command family.
assert_serialized "same tree serializes warnings and consumer build" \
    "$V" warnings "$PROJ_A" -- "$V" build "$CONSUMER_A"

assert_serialized "same tree serializes pack and warnings" \
    "$V" pack "$TREE_A" -- "$V" warnings "$PROJ_A"

assert_serialized "same tree serializes run build phase and warnings" \
    "$V" run "$CONSUMER_A" -- "$V" warnings "$PROJ_A"

assert_serialized "same tree serializes benchmark and warnings" \
    "$V" benchmark "$TREE_A" "$WORKLOAD" NoTracking -- "$V" warnings "$PROJ_A"

assert_serialized "same branch tree serializes benchmark compare and consumer build" \
    "$V" benchmark compare "$TREE_B" "$TREE_A" "$WORKLOAD" NoTracking -- "$V" build "$CONSUMER_A"

# 2. Separate trees run concurrently (second finishes while first still holds TREE_A's lock).
started="$TMP/started-separate"
release="$TMP/release-separate"
entered="$TMP/entered-separate"
rm -f "$started" "$release" "$entered"

HOME="$FAKE_HOME" PATH="$STANDIN:$PATH" \
    TREE_LOCK_MODE=hold TREE_LOCK_STARTED="$started" TREE_LOCK_RELEASE="$release" \
    "$V" warnings "$PROJ_A" >/dev/null 2>&1 &
pid1=$!

if ! wait_for_file "$started"; then
    : > "$release"
    kill "$pid1" 2>/dev/null || true
    wait "$pid1" 2>/dev/null || true
    fail "separate trees: first command never entered dotnet"
else
    s2=0
    timeout 5 env HOME="$FAKE_HOME" PATH="$STANDIN:$PATH" \
        TREE_LOCK_MODE=record TREE_LOCK_ENTERED="$entered" \
        "$V" warnings "$PROJ_B" >/dev/null 2>&1 || s2=$?
    finished_concurrently=0
    [[ $s2 -eq 0 && -f $entered ]] && finished_concurrently=1
    : > "$release"
    s1=0
    wait "$pid1" || s1=$?
    if [[ $finished_concurrently -eq 1 && $s1 -eq 0 ]]; then
        pass "separate trees run concurrently without blocking each other"
    else
        fail "separate trees: concurrent=$finished_concurrently s1=$s1 s2=$s2"
    fi
fi

# 3. Surviving descendant spawned by dotnet must not keep the per-tree lock held after foreground exit.
before_lines=$(wc -l < "$PIDS_FILE")
s1=0
timeout 5 env HOME="$FAKE_HOME" PATH="$STANDIN:$PATH" \
    TREE_LOCK_MODE=spawn-survivor TREE_LOCK_PIDS="$PIDS_FILE" \
    "$V" warnings "$PROJ_A" >/dev/null 2>&1 || s1=$?
after_lines=$(wc -l < "$PIDS_FILE")
child_pid=$(tail -n 1 "$PIDS_FILE")
if [[ $s1 -ne 0 || $after_lines -le $before_lines ]] || ! kill -0 "$child_pid" 2>/dev/null; then
    fail "surviving descendant setup: exit $s1, child_pid='$child_pid'"
else
    s2=0
    timeout 5 env HOME="$FAKE_HOME" PATH="$STANDIN:$PATH" \
        TREE_LOCK_MODE=pass \
        "$V" warnings "$PROJ_A" >/dev/null 2>&1 || s2=$?
    if [[ $s2 -eq 0 ]] && kill -0 "$child_pid" 2>/dev/null; then
        pass "per-tree lock releases on foreground exit while surviving descendant ($child_pid) stays alive"
    else
        fail "per-tree lock stayed held by surviving descendant ($child_pid): next command exit $s2"
    fi
fi

exit $failed
