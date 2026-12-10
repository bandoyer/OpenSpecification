#!/usr/bin/env bash
# Compile-checks every verify-specification feature driver listed in feature-drivers.tsv against
# HEAD and any declared historical baselines, and fails if any */efcore or */inmemory driver folder
# is missing from the manifest. When SPECIFICATION_TEST_SQL_SERVER is set, any manifest driver whose
# paths differ from the merge base with --base (default: origin/main, else origin/HEAD, else main)
# or carry working-tree edits is also executed via `verify run` on net10.0 and net11.0 against both
# project and packed (--package) consumers (packing HEAD lazily once only when a driver changed),
# failing on any non-zero exit. Runs automatically via tests/check.sh.
# Usage: feature-compatibility.sh [--driver <name>] [--base <ref>] [--manifest <file>] [--source-dir <dir>] [--helper <verify>]
set -uo pipefail

HERE=$(cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")" && pwd)
SKILL_DIR=$(cd "$HERE/.." && pwd)
V="$SKILL_DIR/bin/verify"
MANIFEST="$HERE/feature-drivers.tsv"
SOURCE_DIR="$SKILL_DIR"
FILTER_DRIVER=""
BASE_REF=""

while [[ $# -gt 0 ]]; do
    case "$1" in
        --driver) [[ $# -ge 2 ]] || { echo "error: --driver requires a name" >&2; exit 2; }; FILTER_DRIVER=$2; shift 2 ;;
        --base) [[ $# -ge 2 ]] || { echo "error: --base requires a git ref" >&2; exit 2; }; BASE_REF=$2; shift 2 ;;
        --manifest) [[ $# -ge 2 ]] || { echo "error: --manifest requires a path" >&2; exit 2; }; MANIFEST=$2; shift 2 ;;
        --source-dir) [[ $# -ge 2 ]] || { echo "error: --source-dir requires a path" >&2; exit 2; }; SOURCE_DIR=$2; shift 2 ;;
        --helper) [[ $# -ge 2 ]] || { echo "error: --helper requires a path" >&2; exit 2; }; V=$2; shift 2 ;;
        -h|--help)
            echo "Usage: feature-compatibility.sh [--driver <name>] [--base <ref>] [--manifest <file>] [--source-dir <dir>] [--helper <verify>]"
            exit 0
            ;;
        *)
            # Backward-compatible positional helper argument (matches probes.sh / warnings.sh)
            V=$1
            shift
            ;;
    esac
done

[[ -f $MANIFEST ]] || { echo "FAIL: manifest not found: $MANIFEST" >&2; exit 1; }
[[ -d $SOURCE_DIR ]] || { echo "FAIL: source dir not found: $SOURCE_DIR" >&2; exit 1; }

REPO_ROOT=""
SKILL_REL=""
MERGE_BASE=""
if REPO_ROOT=$(git -C "$SOURCE_DIR" rev-parse --show-toplevel 2>/dev/null); then
    SKILL_REL=$(realpath --relative-to="$REPO_ROOT" "$SOURCE_DIR")
    if [[ $SKILL_REL == ..* ]]; then
        SKILL_REL=""
    fi
fi

if [[ -n $BASE_REF ]]; then
    [[ -n $REPO_ROOT && -n $SKILL_REL ]] \
        || { echo "error: --base requires $SOURCE_DIR to be inside a git checkout" >&2; exit 2; }
    MERGE_BASE=$(git -C "$REPO_ROOT" merge-base "$BASE_REF" HEAD 2>/dev/null) \
        || { echo "error: cannot resolve merge base for --base $BASE_REF" >&2; exit 2; }
elif [[ -n $REPO_ROOT && -n $SKILL_REL ]]; then
    for candidate in origin/main origin/HEAD main; do
        if MERGE_BASE=$(git -C "$REPO_ROOT" merge-base "$candidate" HEAD 2>/dev/null); then
            break
        fi
    done
fi

SCRATCH=$(mktemp -d /tmp/verify-specification-compat.XXXXXX)
export VERIFY_SPECIFICATION_SCRATCH=$SCRATCH
trap 'rm -rf -- "$SCRATCH"' EXIT

failed=0
checked=0
pass() { echo "ok: $1"; }
fail() { echo "FAIL: $1"; failed=1; }

declare -A MANIFEST_PATHS=()
declare -A TREE_CACHE=()
declare -A PACKED_CACHE=()
declare -a ROWS=()

while IFS=$'\t' read -r name mode paths packages baselines; do
    [[ -z ${name:-} || $name == \#* ]] && continue
    ROWS+=("$name"$'\t'"$mode"$'\t'"$paths"$'\t'"$packages"$'\t'"$baselines")
    IFS=',' read -ra path_list <<<"$paths"
    for p in "${path_list[@]}"; do
        MANIFEST_PATHS["$p"]=1
    done
done < "$MANIFEST"

# Completeness guard: every */efcore and */inmemory driver directory must appear in the manifest.
if [[ -z $FILTER_DRIVER ]]; then
    missing_dirs=()
    while IFS= read -r dir; do
        rel=${dir#"$SOURCE_DIR"/}
        if [[ -z ${MANIFEST_PATHS["$rel"]+x} ]]; then
            missing_dirs+=("$rel")
        fi
    done < <(find "$SOURCE_DIR" -mindepth 2 -maxdepth 2 -type d \( -name efcore -o -name inmemory \) | sort)

    if [[ ${#missing_dirs[@]} -eq 0 ]]; then
        pass "manifest covers every feature driver directory"
    else
        fail "manifest is missing feature driver directories: ${missing_dirs[*]}"
    fi
fi

PREPARED_TREE=""
ensure_tree() {
    local ref=$1 out
    if [[ -z ${TREE_CACHE["$ref"]+x} ]]; then
        if ! out=$("$V" tree "$ref" 2>&1); then
            PREPARED_TREE=$out
            return 1
        fi
        TREE_CACHE["$ref"]=$out
    fi
    PREPARED_TREE=${TREE_CACHE["$ref"]}
}

ensure_packed_tree() {
    local ref=$1 tree out
    if ! ensure_tree "$ref"; then
        return 1
    fi
    tree=$PREPARED_TREE
    if [[ -z ${PACKED_CACHE["$ref"]+x} ]]; then
        if ! out=$("$V" pack "$tree" 2>&1); then
            PREPARED_TREE=$out
            return 1
        fi
        PACKED_CACHE["$ref"]=1
    fi
    PREPARED_TREE=$tree
}

add_packages() {
    local csproj=$1 packages=$2 spec pkg ver
    [[ $packages == "-" || -z $packages ]] && return 0
    IFS=',' read -ra pkg_list <<<"$packages"
    for spec in "${pkg_list[@]}"; do
        pkg=${spec%%=*}
        ver=${spec#*=}
        sed -i "s|\(<PackageReference Include=\"Microsoft\.EntityFrameworkCore\.SqlServer\"[^>]*/>\)|\1\n    <PackageReference Include=\"$pkg\" Version=\"$ver\" />|" "$csproj"
    done
}

# Reuse one consumer directory per (ref, mode, packages, framework, pkg_mode) to avoid redundant restores.
declare -A CONSUMER_CACHE=()
declare -A TEMPLATE_SNAPSHOT=()
PREPARED_CONSUMER=""
PREPARED_SNAP=""

prepare_consumer() {
    local ref=$1 mode=$2 packages=$3 fw=${4:-net11.0} pkg_mode=${5:-project} key tree c snap safe_name
    local -a consumer_args=()
    key="${ref}|${mode}|${packages}|${fw}|${pkg_mode}"
    if [[ -z ${CONSUMER_CACHE["$key"]+x} ]]; then
        if [[ $pkg_mode == package ]]; then
            if ! ensure_packed_tree "$ref"; then
                PREPARED_CONSUMER=$PREPARED_TREE
                return 1
            fi
            consumer_args+=(--package)
        else
            if ! ensure_tree "$ref"; then
                PREPARED_CONSUMER=$PREPARED_TREE
                return 1
            fi
        fi
        tree=$PREPARED_TREE
        safe_name=$(printf '%s' "$key" | tr -c 'A-Za-z0-9._-' '-')
        if ! c=$("$V" efcore-consumer --framework "$fw" "${consumer_args[@]}" "$tree" "compat-$safe_name" 2>&1); then
            PREPARED_CONSUMER=$c
            return 1
        fi
        add_packages "$c/Consumer.csproj" "$packages"
        snap="$SCRATCH/snap-$safe_name"
        if [[ ! -d $snap ]]; then
            mkdir -p "$snap"
            cp "$c"/*.cs "$snap/"
        fi
        CONSUMER_CACHE["$key"]=$c
        TEMPLATE_SNAPSHOT["$key"]=$snap
    fi
    PREPARED_CONSUMER=${CONSUMER_CACHE["$key"]}
    PREPARED_SNAP=${TEMPLATE_SNAPSHOT["$key"]}
}

driver_paths_changed() {
    local paths_csv=$1 p repo_path
    [[ -n $MERGE_BASE && -n $SKILL_REL ]] || return 1
    local -a dpaths=()
    IFS=',' read -ra dpaths <<<"$paths_csv"
    for p in "${dpaths[@]}"; do
        repo_path="$SKILL_REL/$p"
        if [[ -n $(git -C "$REPO_ROOT" diff --name-only "$MERGE_BASE" -- "$repo_path" 2>/dev/null) ]] \
            || [[ -n $(git -C "$REPO_ROOT" ls-files --others --exclude-standard -- "$repo_path" 2>/dev/null) ]]; then
            return 0
        fi
    done
    return 1
}

LAST_BUILT_CONSUMER=""
build_driver() {
    local label=$1 ref=$2 mode=$3 paths_csv=$4 packages=$5 fw=$6 pkg_mode=${7:-project}
    local c snap p src out bad_probes bad_warns diag copy_ok=1
    local -a dpaths=() sources=()
    LAST_BUILT_CONSUMER=""

    if ! prepare_consumer "$ref" "$mode" "$packages" "$fw" "$pkg_mode"; then
        fail "$label: consumer setup failed: ${PREPARED_CONSUMER//$'\n'/ | }"
        return 1
    fi
    c=$PREPARED_CONSUMER
    snap=$PREPARED_SNAP

    # The consumer's code goes through `verify replace-sources`: replace mode takes the listed paths alone, and
    # overlay mode takes them beside the template's files from the snapshot.
    if [[ $mode == overlay ]]; then
        sources+=("$snap"/*.cs)
    fi
    IFS=',' read -ra dpaths <<<"$paths_csv"
    for p in "${dpaths[@]}"; do
        src="$SOURCE_DIR/$p"
        if [[ -d $src ]]; then
            sources+=("$src"/*.cs)
        elif [[ -f $src ]]; then
            sources+=("$src")
        else
            fail "$label: missing path $src"
            copy_ok=0
        fi
    done
    [[ $copy_ok -eq 1 ]] || return 1

    if ! out=$("$V" replace-sources "$c" "${sources[@]}" 2>&1); then
        fail "$label: replace-sources failed: ${out//$'\n'/ | }"
        return 1
    fi

    if out=$("$V" build "$c" 2>&1); then
        bad_probes=$(grep '^probe ' <<<"$out" | grep -vE '^probe [^ ]+ \([^)]+\): got (.*); an annotated provider gives \1$' || true)
        bad_warns=$(grep -E '^warning [^ ]+ (CS|OSPEC)[0-9]+ ' <<<"$out" | grep -v 'Probes\.cs:' || true)
        if [[ -n $bad_probes ]]; then
            fail "$label: probe mismatch: $bad_probes"
            return 1
        elif [[ -n $bad_warns ]]; then
            fail "$label: unexpected C#/analyzer warnings: $bad_warns"
            return 1
        fi
        LAST_BUILT_CONSUMER=$c
        return 0
    else
        diag=$(grep -E 'error [A-Z]+[0-9]+:|build: exit' <<<"$out" | head -5)
        fail "$label: build failed: ${diag//$'\n'/ | }"
        return 1
    fi
}

run_changed_driver() {
    local name=$1 mode=$2 paths_csv=$3 packages=$4 fw=$5 consumer=${6:-} pkg_mode=${7:-project}
    local run_label="$name on HEAD ($mode, run $fw)" out diag
    if [[ $pkg_mode == package ]]; then
        run_label="$name on HEAD ($mode, run $fw --package)"
    fi

    if [[ -z $consumer ]]; then
        if ! build_driver "$run_label" HEAD "$mode" "$paths_csv" "$packages" "$fw" "$pkg_mode"; then
            return 1
        fi
        consumer=$LAST_BUILT_CONSUMER
    fi

    if out=$("$V" run "$consumer" 2>&1); then
        pass "$run_label"
        return 0
    else
        diag=$(grep -E '^FAIL |^FAILED|^Unhandled|Exception|run: exit' <<<"$out" | head -5 || true)
        [[ -n $diag ]] || diag=$(tail -n 5 <<<"$out")
        fail "$run_label: ${diag//$'\n'/ | }"
        return 1
    fi
}

for row in "${ROWS[@]}"; do
    IFS=$'\t' read -r name mode paths packages baselines <<<"$row"
    if [[ -n $FILTER_DRIVER && $name != "$FILTER_DRIVER" ]]; then
        continue
    fi

    IFS=',' read -ra ref_list <<<"$baselines"

    for ref in "${ref_list[@]}"; do
        case_label="$name on $ref ($mode)"
        checked=$((checked + 1))

        if build_driver "$case_label" "$ref" "$mode" "$paths" "$packages" net11.0 project; then
            head_consumer=$LAST_BUILT_CONSUMER
            pass "$case_label"
            if [[ $ref == HEAD && -n ${SPECIFICATION_TEST_SQL_SERVER:-} ]] && driver_paths_changed "$paths"; then
                run_changed_driver "$name" "$mode" "$paths" "$packages" net10.0 "" project || true
                run_changed_driver "$name" "$mode" "$paths" "$packages" net11.0 "$head_consumer" project || true
                run_changed_driver "$name" "$mode" "$paths" "$packages" net10.0 "" package || true
                run_changed_driver "$name" "$mode" "$paths" "$packages" net11.0 "" package || true
            fi
        fi
    done
done

if [[ $checked -eq 0 ]]; then
    fail "no drivers matched (filter: ${FILTER_DRIVER:-<none>})"
fi

exit "$failed"
