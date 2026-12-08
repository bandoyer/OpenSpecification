#!/usr/bin/env bash
# Compile-checks every verify-specification feature driver listed in feature-drivers.tsv against
# HEAD and any declared historical baselines, and fails if any */efcore or */inmemory driver folder
# is missing from the manifest. Runs automatically via tests/check.sh. Needs a .NET SDK, no SQL Server.
# Usage: feature-compatibility.sh [--driver <name>] [--manifest <file>] [--source-dir <dir>] [--helper <verify>]
set -uo pipefail

HERE=$(cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")" && pwd)
SKILL_DIR=$(cd "$HERE/.." && pwd)
V="$SKILL_DIR/bin/verify"
MANIFEST="$HERE/feature-drivers.tsv"
SOURCE_DIR="$SKILL_DIR"
FILTER_DRIVER=""

while [[ $# -gt 0 ]]; do
    case "$1" in
        --driver) [[ $# -ge 2 ]] || { echo "error: --driver requires a name" >&2; exit 2; }; FILTER_DRIVER=$2; shift 2 ;;
        --manifest) [[ $# -ge 2 ]] || { echo "error: --manifest requires a path" >&2; exit 2; }; MANIFEST=$2; shift 2 ;;
        --source-dir) [[ $# -ge 2 ]] || { echo "error: --source-dir requires a path" >&2; exit 2; }; SOURCE_DIR=$2; shift 2 ;;
        --helper) [[ $# -ge 2 ]] || { echo "error: --helper requires a path" >&2; exit 2; }; V=$2; shift 2 ;;
        -h|--help)
            echo "Usage: feature-compatibility.sh [--driver <name>] [--manifest <file>] [--source-dir <dir>] [--helper <verify>]"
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

SCRATCH=$(mktemp -d /tmp/verify-specification-compat.XXXXXX)
export VERIFY_SPECIFICATION_SCRATCH=$SCRATCH
trap 'rm -rf -- "$SCRATCH"' EXIT

failed=0
checked=0
pass() { echo "ok: $1"; }
fail() { echo "FAIL: $1"; failed=1; }

declare -A MANIFEST_PATHS=()
declare -A TREE_CACHE=()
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

ensure_tree() {
    local ref=$1
    if [[ -z ${TREE_CACHE["$ref"]+x} ]]; then
        TREE_CACHE["$ref"]=$("$V" tree "$ref") || return 1
    fi
    printf '%s\n' "${TREE_CACHE["$ref"]}"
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

# Reuse one consumer directory per (ref, mode, packages) to avoid redundant restores.
declare -A CONSUMER_CACHE=()
declare -A TEMPLATE_SNAPSHOT=()

prepare_consumer() {
    local ref=$1 mode=$2 packages=$3 key tree c snap
    key="${ref}|${mode}|${packages}"
    if [[ -z ${CONSUMER_CACHE["$key"]+x} ]]; then
        tree=$(ensure_tree "$ref") || return 1
        local safe_name
        safe_name=$(printf '%s' "$key" | tr -c 'A-Za-z0-9._-' '-')
        c=$("$V" efcore-consumer "$tree" "compat-$safe_name") || return 1
        add_packages "$c/Consumer.csproj" "$packages"
        snap="$SCRATCH/snap-$safe_name"
        mkdir -p "$snap"
        cp "$c"/*.cs "$snap/"
        CONSUMER_CACHE["$key"]=$c
        TEMPLATE_SNAPSHOT["$key"]=$snap
    else
        c=${CONSUMER_CACHE["$key"]}
    fi
    printf '%s\n' "$c"
}

for row in "${ROWS[@]}"; do
    IFS=$'\t' read -r name mode paths packages baselines <<<"$row"
    if [[ -n $FILTER_DRIVER && $name != "$FILTER_DRIVER" ]]; then
        continue
    fi

    IFS=',' read -ra path_list <<<"$paths"
    IFS=',' read -ra ref_list <<<"$baselines"

    for ref in "${ref_list[@]}"; do
        case_label="$name on $ref ($mode)"
        checked=$((checked + 1))

        if ! c=$(prepare_consumer "$ref" "$mode" "$packages" 2>&1); then
            fail "$case_label: consumer setup failed: $c"
            continue
        fi

        # The consumer's code goes through `verify replace-sources`: replace mode takes the listed paths alone, and
        # overlay mode takes them beside the template's files from the snapshot.
        sources=()
        if [[ $mode == overlay ]]; then
            # prepare_consumer runs in a subshell, so its caches don't reach here; the snapshot's path is fixed.
            sources+=("$SCRATCH/snap-$(printf '%s' "${ref}|${mode}|${packages}" | tr -c 'A-Za-z0-9._-' '-')"/*.cs)
        fi
        copy_ok=1
        for p in "${path_list[@]}"; do
            src="$SOURCE_DIR/$p"
            if [[ -d $src ]]; then
                sources+=("$src"/*.cs)
            elif [[ -f $src ]]; then
                sources+=("$src")
            else
                fail "$case_label: missing path $src"
                copy_ok=0
            fi
        done
        [[ $copy_ok -eq 1 ]] || continue
        if ! out=$("$V" replace-sources "$c" "${sources[@]}" 2>&1); then
            fail "$case_label: replace-sources failed: ${out//$'\n'/ | }"
            continue
        fi

        if out=$("$V" build "$c" 2>&1); then
            bad_probes=$(grep '^probe ' <<<"$out" | grep -vE '^probe [^ ]+ \([^)]+\): got (.*); an annotated provider gives \1$' || true)
            bad_cs_warns=$(grep -E '^warning .*: CS[0-9]+' <<<"$out" | grep -v 'Probes\.cs:' || true)
            if [[ -n $bad_probes ]]; then
                fail "$case_label: probe mismatch: $bad_probes"
            elif [[ -n $bad_cs_warns ]]; then
                fail "$case_label: unexpected C# warnings: $bad_cs_warns"
            else
                pass "$case_label"
            fi
        else
            diag=$(grep -E 'error [A-Z]+[0-9]+:|build: exit' <<<"$out" | head -5)
            fail "$case_label: build failed: $diag"
        fi
    done
done

if [[ $checked -eq 0 ]]; then
    fail "no drivers matched (filter: ${FILTER_DRIVER:-<none>})"
fi

exit "$failed"
