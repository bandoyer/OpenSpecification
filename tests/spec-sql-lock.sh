#!/usr/bin/env bash
# Deterministic regression test for spec-sql flock ownership in tests/check.sh and
# .agents/skills/verify-specification/bin/verify:
# 1. Surviving child processes spawned by dotnet (such as VBCSCompiler) must NOT inherit the
#    flock descriptor and keep the lock held after the foreground command exits.
# 2. Concurrent foreground commands MUST still be excluded while the foreground command runs.
# 3. verify run MUST wait its turn while an unrelated process holds the lock, and MUST refuse at once, naming the
#    unwrapped command, when it runs inside a caller that already holds the lock.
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

# A runner started inside a command that already holds $LOCK must refuse at once, naming the unwrapped command,
# instead of waiting on its own caller's lock until something kills it.
check_nested_refusal() {
    local label="$1" holder="$2"
    shift 2
    local out="$TMP/nested-${label//[^a-zA-Z0-9]/_}" status=0
    timeout 10 env \
        HOME="$FAKE_HOME" \
        PATH="$FAKE_BIN:$PATH" \
        VERIFY_SPECIFICATION_SCRATCH="$SCRATCH" \
        FAKE_DOTNET_MODE="spawn-survivor" \
        FAKE_PIDS_FILE="$PIDS_FILE" \
        bash -c "$holder" nested "$LOCK" "$@" >/dev/null 2>"$out" || status=$?
    if [[ $status -eq 124 ]]; then
        echo "fail: $label waited on its caller's lock until the 10-second timeout" >&2
        exit 1
    fi
    if [[ $status -eq 0 ]]; then
        echo "fail: $label ran under its caller's lock instead of refusing" >&2
        exit 1
    fi
    if ! grep -q 'already holds' "$out" || ! grep -qF "run it without the outer flock: verify run ${!#}" "$out"; then
        echo "fail: $label exited $status without naming the unwrapped command:" >&2
        cat "$out" >&2
        exit 1
    fi
    if ! flock --nonblock "$LOCK" true; then
        echo "fail: $label left $LOCK locked after refusing" >&2
        exit 1
    fi
    echo "ok: $label refuses at once (exit $status) and names the unwrapped command"
}

# A runner that finds $LOCK held by an unrelated process must still wait its turn, then run.
check_sibling_wait() {
    local label="$1"
    shift
    local release="$TMP/release-sibling-${label//[^a-zA-Z0-9]/_}" holder_pid runner_pid
    rm -f "$release"
    flock --close "$LOCK" bash -c 'while [[ ! -f $1 ]]; do sleep 0.05; done' sibling "$release" &
    holder_pid=$!
    local waited=0
    while flock --nonblock "$LOCK" true; do
        sleep 0.05
        waited=$((waited + 1))
        [[ $waited -le 100 ]] || { echo "fail: the sibling holder never took $LOCK" >&2; exit 1; }
    done

    env \
        HOME="$FAKE_HOME" \
        PATH="$FAKE_BIN:$PATH" \
        VERIFY_SPECIFICATION_SCRATCH="$SCRATCH" \
        FAKE_DOTNET_MODE="spawn-survivor" \
        FAKE_PIDS_FILE="$PIDS_FILE" \
        "$@" >/dev/null &
    runner_pid=$!

    sleep 1
    if ! kill -0 "$runner_pid" 2>/dev/null; then
        : > "$release"
        wait "$holder_pid" || true
        echo "fail: $label exited while an unrelated process held $LOCK instead of waiting its turn" >&2
        exit 1
    fi

    : > "$release"
    wait "$holder_pid"
    if ! timeout 10 tail --pid="$runner_pid" -f /dev/null; then
        kill "$runner_pid" 2>/dev/null || true
        echo "fail: $label did not finish after the sibling released $LOCK" >&2
        exit 1
    fi
    if ! wait "$runner_pid"; then
        echo "fail: $label failed after waiting for the sibling's lock" >&2
        exit 1
    fi
    echo "ok: $label waits while an unrelated process holds $LOCK, then runs"
}

check_descendant_release "tests/check.sh --filter (multi-target)" \
    "$ROOT/tests/check.sh" --filter "FakeFilter" target-one.csproj target-two.csproj

check_foreground_exclusion "tests/check.sh --filter" \
    "$ROOT/tests/check.sh" --filter "FakeFilter" target-one.csproj

check_descendant_release "verify run" \
    "$ROOT/.agents/skills/verify-specification/bin/verify" run "$SCRATCH/consumers/fake-consumer"

check_foreground_exclusion "verify run" \
    "$ROOT/.agents/skills/verify-specification/bin/verify" run "$SCRATCH/consumers/fake-consumer"

check_sibling_wait "verify run" \
    "$ROOT/.agents/skills/verify-specification/bin/verify" run "$SCRATCH/consumers/fake-consumer"

check_nested_refusal "verify run under flock --close" 'flock --close "$1" "${@:2}"' \
    "$ROOT/.agents/skills/verify-specification/bin/verify" run "$SCRATCH/consumers/fake-consumer"

check_nested_refusal "verify run under flock" 'flock "$1" "${@:2}"' \
    "$ROOT/.agents/skills/verify-specification/bin/verify" run "$SCRATCH/consumers/fake-consumer"

check_nested_refusal "verify run under a held descriptor" 'exec 9>"$1"; flock 9; "${@:2}"' \
    "$ROOT/.agents/skills/verify-specification/bin/verify" run "$SCRATCH/consumers/fake-consumer"

echo "PASSED: all spec-sql lock ownership checks passed."
