#!/usr/bin/env bash
# Deterministic regression test for spec-sql flock ownership in tests/check.sh and
# .agents/skills/verify-specification/bin/verify:
# 1. Surviving child processes spawned by dotnet (such as VBCSCompiler) must NOT inherit the
#    flock descriptor and keep the lock held after the foreground command exits.
# 2. Concurrent foreground commands MUST still be excluded while the foreground command runs.
set -euo pipefail

ROOT=$(cd "$(dirname "$0")/.." && pwd)
TMP=$(mktemp -d "${TMPDIR:-/tmp}/spec-sql-lock-test.XXXXXX")
SCRATCH="/tmp/verify-specification-locktest-$$"
PIDS_FILE="$TMP/child-pids"
: > "$PIDS_FILE"

cleanup() {
    while IFS= read -r pid; do
        [[ -n $pid ]] && kill "$pid" 2>/dev/null || true
    done < "$PIDS_FILE"
    rm -rf -- "$TMP" "$SCRATCH"
}
trap cleanup EXIT

FAKE_BIN="$TMP/bin"
FAKE_HOME="$TMP/home"
mkdir -p "$FAKE_BIN" "$FAKE_HOME/.cache" "$SCRATCH/consumers/fake-consumer"
touch "$SCRATCH/consumers/fake-consumer/.verify-made" "$SCRATCH/consumers/fake-consumer/Consumer.csproj"

cat > "$FAKE_BIN/dotnet" <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
subcmd="${1:-}"

if [[ "${FAKE_DOTNET_MODE:-}" == "spawn-survivor" ]]; then
    if [[ "$subcmd" == "test" || "$subcmd" == "run" ]]; then
        sleep 30 >/dev/null 2>&1 </dev/null &
        echo "$!" >> "$FAKE_PIDS_FILE"
    fi
    exit 0
fi

if [[ "${FAKE_DOTNET_MODE:-}" == "hold-foreground" ]]; then
    if [[ "$subcmd" == "test" || "$subcmd" == "run" ]]; then
        : > "$FAKE_STARTED_FILE"
        while [[ ! -f "$FAKE_RELEASE_FILE" ]]; do
            sleep 0.05
        done
    fi
    exit 0
fi

echo "unexpected FAKE_DOTNET_MODE=${FAKE_DOTNET_MODE:-}" >&2
exit 2
EOF
chmod +x "$FAKE_BIN/dotnet"

LOCK="$FAKE_HOME/.cache/specification-spec-sql.lock"

check_descendant_release() {
    local label="$1"
    shift
    local before_lines after_lines
    before_lines=$(wc -l < "$PIDS_FILE")
    if ! timeout 5 env \
        HOME="$FAKE_HOME" \
        PATH="$FAKE_BIN:$PATH" \
        VERIFY_SPECIFICATION_SCRATCH="$SCRATCH" \
        FAKE_DOTNET_MODE="spawn-survivor" \
        FAKE_PIDS_FILE="$PIDS_FILE" \
        "$@" >/dev/null; then
        echo "fail: $label timed out or failed while waiting for lock release" >&2
        exit 1
    fi
    after_lines=$(wc -l < "$PIDS_FILE")
    if [[ "$after_lines" -le "$before_lines" ]]; then
        echo "fail: $label did not spawn a surviving child" >&2
        exit 1
    fi
    local child_pid
    child_pid=$(tail -n 1 "$PIDS_FILE")
    if ! kill -0 "$child_pid" 2>/dev/null; then
        echo "fail: $label surviving child ($child_pid) already exited before lock check" >&2
        exit 1
    fi
    if ! flock --nonblock "$LOCK" true; then
        echo "fail: $label left $LOCK locked after foreground exit (surviving child $child_pid inherited lock fd)" >&2
        exit 1
    fi
    echo "ok: $label releases lock on foreground exit while surviving child ($child_pid) is still alive"
}

check_foreground_exclusion() {
    local label="$1"
    shift
    local started="$TMP/started-${label//[^a-zA-Z0-9]/_}"
    local release="$TMP/release-${label//[^a-zA-Z0-9]/_}"
    rm -f "$started" "$release"

    env \
        HOME="$FAKE_HOME" \
        PATH="$FAKE_BIN:$PATH" \
        VERIFY_SPECIFICATION_SCRATCH="$SCRATCH" \
        FAKE_DOTNET_MODE="hold-foreground" \
        FAKE_STARTED_FILE="$started" \
        FAKE_RELEASE_FILE="$release" \
        "$@" >/dev/null &
    local runner_pid=$!

    local waited=0
    while [[ ! -f "$started" ]]; do
        sleep 0.05
        waited=$((waited + 1))
        if [[ $waited -gt 100 ]]; then
            kill "$runner_pid" 2>/dev/null || true
            echo "fail: $label did not reach foreground command" >&2
            exit 1
        fi
    done

    if flock --nonblock "$LOCK" true; then
        : > "$release"
        wait "$runner_pid" || true
        echo "fail: $label did NOT hold $LOCK while foreground command was running" >&2
        exit 1
    fi

    : > "$release"
    wait "$runner_pid"

    if ! flock --nonblock "$LOCK" true; then
        echo "fail: $label did not release $LOCK after foreground command exited" >&2
        exit 1
    fi
    echo "ok: $label excludes concurrent runners during foreground execution and releases on exit"
}

check_descendant_release "tests/check.sh --filter (multi-target)" \
    "$ROOT/tests/check.sh" --filter "FakeFilter" target-one.csproj target-two.csproj

check_foreground_exclusion "tests/check.sh --filter" \
    "$ROOT/tests/check.sh" --filter "FakeFilter" target-one.csproj

check_descendant_release "verify run" \
    "$ROOT/.agents/skills/verify-specification/bin/verify" run "$SCRATCH/consumers/fake-consumer"

check_foreground_exclusion "verify run" \
    "$ROOT/.agents/skills/verify-specification/bin/verify" run "$SCRATCH/consumers/fake-consumer"

echo "PASSED: all spec-sql lock ownership checks passed."
