#!/usr/bin/env bash
# Locks the verify helper's guards. Cleanup, each command that writes into a folder, and the docs-example helpers refuse a decoy outside the
# scratch root, a path that climbs out with .., a folder inside a scratch item, and a link out of the scratch root,
# while cleanup of an item the helper made still succeeds. It also rejects a raw deletion of a consumer's .cs files in
# the recipes and consumer helpers, which must go through `verify replace-sources`. The [pr] suite in skillflow.toml runs it.
# Usage: guards.sh [<helper>], where the helper defaults to ../bin/verify; prints one line per case, exits 1 on a failure.
set -uo pipefail

HERE=$(cd "$(dirname "$(realpath "${BASH_SOURCE[0]}")")" && pwd)
V=${1:-$HERE/../bin/verify}
# mktemp names, since $$ is the same in every sandboxed run.
SCRATCH=$(mktemp -d /tmp/verify-specification-guards.XXXXXX)
export VERIFY_SPECIFICATION_SCRATCH=$SCRATCH
ESCAPE=$SCRATCH-escape
DECOYS=()
trap 'rm -rf -- "$SCRATCH" "$ESCAPE" "${DECOYS[@]}"' EXIT

failed=0
pass() { echo "ok: $1"; }
fail() { echo "FAIL: $1"; failed=1; }

# A decoy carries the helper's marker and a project file, so only the path checks stand between it and the helper.
new_decoy() {
    local decoy
    decoy=$(mktemp -d /tmp/verify-specification-decoy.XXXXXX)
    echo keep > "$decoy/keep"
    echo decoy > "$decoy/.verify-made"
    echo "<Project" > "$decoy/Consumer.csproj"
    echo "class Customer {}" > "$decoy/Customer.cs"
    DECOYS+=("$decoy")
}
snapshot() { (cd "$1" 2>/dev/null && find . -printf '%p %s\n' | sort && cat keep); }

# refuses <case> <helper arguments>: expects the helper to refuse, and the case's own decoy to stay as it was. In the
# arguments, @DECOY@ names that decoy, @DECOYNAME@ its name in /tmp, and @LINK@ a link to it in the scratch root.
refuses() {
    local case=$1 decoy link before out status arg
    local -a args=()
    shift
    new_decoy
    decoy=${DECOYS[-1]}
    link=$SCRATCH/consumers/link-${#DECOYS[@]}
    ln -s "$decoy" "$link"
    before=$(snapshot "$decoy")
    for arg; do
        arg=${arg//@DECOYNAME@/$(basename "$decoy")}
        arg=${arg//@DECOY@/$decoy}
        args+=("${arg//@LINK@/$link}")
    done
    out=$("$V" "${args[@]}" 2>&1) && status=0 || status=$?
    rm -f -- "$link"
    if [[ $status -eq 0 || $out != *refused* ]]; then
        fail "$case: exit $status, output: ${out//$'\n'/ | }"
    elif [[ $(snapshot "$decoy") != "$before" ]]; then
        fail "$case: the decoy changed"
    else
        pass "$case"
    fi
}

# Recipes and consumer helpers replace a consumer's code only through `verify replace-sources`, whose checks a raw
# `rm "$C"/*.cs` skips: a mistyped or empty variable then deletes another folder's files. This scan rejects a raw
# deletion of .cs files in the feature recipes, the docs-example helpers, and the test scripts that drive consumers.
SKILL_ROOT=$(cd "$HERE/.." && pwd)
raw=$(cd "$SKILL_ROOT" && grep -nE '(^|[;&|({[:space:]])rm[[:space:]][^#]*\.cs\b|find[[:space:]][^#]*\.cs[^#]*-delete' \
    features/*.md ./*/docs-example.sh tests/feature-compatibility.sh tests/compile-fail.sh 2>/dev/null)
if [[ -z $raw ]]; then
    pass "recipes and consumer helpers replace consumer code only through verify replace-sources"
else
    fail "raw .cs deletion outside verify replace-sources; use \`verify replace-sources \"\$C\" <file.cs>...\`: ${raw//$'\n'/ | }"
fi

TREE=$("$V" tree HEAD)
if [[ -n $TREE && -d $TREE/src ]]; then pass "tree exports HEAD to $TREE"; else echo "FAIL: verify tree HEAD made no tree"; exit 1; fi

refuses "cleanup of a decoy outside the scratch root" cleanup @DECOY@
refuses "cleanup of a path that climbs out with .." cleanup "$SCRATCH/trees/../../@DECOYNAME@"
refuses "cleanup of a link out of the scratch root" cleanup @LINK@
refuses "cleanup of a folder inside a scratch item" cleanup "$TREE/src"
[[ -d $TREE/src ]] || fail "cleanup removed $TREE/src"
refuses "efcore-consumer from a decoy tree" efcore-consumer @DECOY@ decoy
refuses "efcore-consumer from a folder inside a tree" efcore-consumer "$TREE/src" inside
refuses "efcore-consumer with a name that climbs out" efcore-consumer "$TREE" "../../$(basename "$ESCAPE")"
[[ ! -e $ESCAPE ]] || fail "efcore-consumer wrote $ESCAPE"
refuses "pack of a decoy tree" pack @DECOY@
refuses "pack of a folder inside a tree" pack "$TREE/src"
mkdir "$TREE/feed"
refuses "package-consumer from a decoy tree" package-consumer @DECOY@ migration decoy
refuses "package-consumer with a name that climbs out" package-consumer "$TREE" migration "../../$(basename "$ESCAPE")"
[[ ! -e $ESCAPE ]] || fail "package-consumer wrote $ESCAPE"
refuses "package-consumer with a template that climbs out" package-consumer "$TREE" "../../@DECOYNAME@" decoy-template
PACKAGES=$("$V" package-consumer "$TREE" migration guards-packages)
if [[ -n $PACKAGES && -f $PACKAGES/NuGet.config && -f $PACKAGES/Consumer.csproj ]] && grep -qF "value=\"$TREE/feed\"" "$PACKAGES/NuGet.config"; then
    pass "package-consumer makes $PACKAGES from its template, restoring from the tree's feed"
else
    fail "package-consumer made no NuGet.config naming $TREE/feed in '$PACKAGES'"
fi
[[ -z $PACKAGES ]] || "$V" cleanup "$PACKAGES" >/dev/null
refuses "efcore-consumer --package with a name that climbs out" efcore-consumer --package "$TREE" "../../$(basename "$ESCAPE")"
[[ ! -e $ESCAPE ]] || fail "efcore-consumer --package wrote $ESCAPE"
refuses "efcore-consumer --package from a decoy tree" efcore-consumer --package @DECOY@ decoy
refuses "efcore-consumer --framework with a path for a framework" efcore-consumer --framework "../../@DECOYNAME@" "$TREE" decoy-framework
# --package names the provider package at its project's <Version>, and --framework sets the framework and the SQL Server
# provider's version, which is the EF Core version Directory.Packages.props gives that framework.
L=$("$V" library "$TREE")
DEFAULT_FRAMEWORK=$(sed -n 's/^DEFAULT_FRAMEWORK=//p' "$V")
PROVIDER_VERSION=$(sed -nE 's/.*<Version>([^<]+)<\/Version>.*/\1/p' "$TREE/src/$L.EntityFrameworkCore/$L.EntityFrameworkCore.csproj" | head -1)
if [[ -z $PROVIDER_VERSION && -f $TREE/src/Directory.Build.props ]]; then
    PROVIDER_VERSION=$(sed -nE 's/.*<Version>([^<]+)<\/Version>.*/\1/p' "$TREE/src/Directory.Build.props" | head -1)
fi
NET10_EFCORE=$(sed -n "/== 'net10.0'/,/<\/ItemGroup>/p" "$TREE/Directory.Packages.props" \
    | sed -nE 's/.*Include="Microsoft\.EntityFrameworkCore" Version="([^"]+)".*/\1/p' | head -1)
if [[ $NET10_EFCORE =~ ^\$\(([A-Za-z0-9_]+)\)$ ]]; then
    NET10_EFCORE=$(sed -nE "s|.*<${BASH_REMATCH[1]}>([^<]+)</${BASH_REMATCH[1]}>.*|\1|p" "$TREE/Directory.Packages.props" | head -1)
fi
OPTIONS=$("$V" efcore-consumer --package --framework net10.0 "$TREE" guards-options)
if [[ -n $OPTIONS && -n $PROVIDER_VERSION && -n $NET10_EFCORE ]] \
    && grep -qF "<TargetFramework>net10.0</TargetFramework>" "$OPTIONS/Consumer.csproj" \
    && grep -qF "<PackageReference Include=\"$L.EntityFrameworkCore\" Version=\"$PROVIDER_VERSION\" />" "$OPTIONS/Consumer.csproj" \
    && grep -qF "Include=\"Microsoft.EntityFrameworkCore.SqlServer\" Version=\"$NET10_EFCORE\"" "$OPTIONS/Consumer.csproj" \
    && ! grep -q '<ProjectReference\|@[A-Z]*@' "$OPTIONS/Consumer.csproj" \
    && grep -qF "value=\"$TREE/feed\"" "$OPTIONS/NuGet.config"; then
    pass "efcore-consumer --package --framework net10.0 references $L.EntityFrameworkCore $PROVIDER_VERSION from the feed, with SQL Server provider $NET10_EFCORE"
else
    fail "efcore-consumer --package --framework net10.0 made '$OPTIONS', whose project is: $(tr '\n' ' ' < "$OPTIONS/Consumer.csproj" 2>/dev/null)"
fi
[[ -z $OPTIONS ]] || "$V" cleanup "$OPTIONS" >/dev/null
rmdir "$TREE/feed"
out=$("$V" efcore-consumer --package "$TREE" guards-no-feed 2>&1) && status=0 || status=$?
if [[ $status -ne 0 && $out == *"has no feed"* && ! -e $SCRATCH/consumers/guards-no-feed ]]; then
    pass "efcore-consumer --package from a tree without a feed stops before it writes"
else
    fail "efcore-consumer --package without a feed: exit $status, output: ${out//$'\n'/ | }"
fi
# A commit can hold a log's path as a link, and git archive keeps it in the tree. pack and warnings must unlink it rather
# than write through it. A stand-in dotnet prints one line and succeeds, so no real build runs.
STANDIN=$(mktemp -d /tmp/verify-specification-standin.XXXXXX)
DECOYS+=("$STANDIN")
printf '#!/usr/bin/env bash\necho "stand-in dotnet $1"\n' > "$STANDIN/dotnet"
chmod +x "$STANDIN/dotnet"
WARNINGS_PROJECT=$(cd "$TREE" && ls src/*.EntityFrameworkCore/*.csproj | head -1)
WARNINGS_LOG=$TREE/warnings-$(basename "$WARNINGS_PROJECT" .csproj).log
for planted in "pack:$TREE/pack.log" "warnings:$WARNINGS_LOG"; do
    command=${planted%%:*} link=${planted#*:}
    new_decoy
    sentinel=${DECOYS[-1]}/keep
    ln -s "$sentinel" "$link"
    if [[ $command == pack ]]; then
        out=$(PATH=$STANDIN:$PATH "$V" pack "$TREE" 2>&1) && status=0 || status=$?
    else
        out=$(PATH=$STANDIN:$PATH "$V" warnings "$TREE/$WARNINGS_PROJECT" 2>&1) && status=0 || status=$?
    fi
    if [[ $(cat "$sentinel") == keep && ! -L $link ]]; then
        pass "$command unlinks a planted log link rather than write through it"
    else
        fail "$command with a planted log link: exit $status, sentinel now '$(cat "$sentinel")', output: ${out//$'\n'/ | }"
    fi
    rm -rf -- "$link" "$TREE/feed"
done
refuses "build of a decoy consumer" build @DECOY@
refuses "build through a link out of the scratch root" build @LINK@
refuses "build of a folder inside a scratch item" build "$TREE/src"
SOURCES=$(mktemp -d /tmp/verify-specification-sources.XXXXXX)
DECOYS+=("$SOURCES")
echo "class Replacement {}" > "$SOURCES/Replacement.cs"
echo "not code" > "$SOURCES/notes.txt"
refuses "replace-sources into a decoy consumer" replace-sources @DECOY@ "$SOURCES/Replacement.cs"
refuses "replace-sources through a link out of the scratch root" replace-sources @LINK@ "$SOURCES/Replacement.cs"
refuses "replace-sources into a path that climbs out with .." replace-sources "$SCRATCH/consumers/../../@DECOYNAME@" "$SOURCES/Replacement.cs"
refuses "replace-sources into a folder inside a scratch item" replace-sources "$TREE/src" "$SOURCES/Replacement.cs"

# Each docs-example helper writes a consumer's code through replace-sources, so it refuses the same folders: an
# unmarked one, a decoy carrying a forged marker outside the scratch root, and a link to that decoy in consumers/.
for helper in "$HERE"/../*/docs-example.sh; do
    name=$(basename "$(dirname "$helper")")
    for kind in unrelated decoy link; do
        new_decoy
        dest=${DECOYS[-1]} target=${DECOYS[-1]}
        [[ $kind == unrelated ]] && rm -f -- "$dest/.verify-made"
        if [[ $kind == link ]]; then target=$SCRATCH/consumers/link-$name; ln -s "$dest" "$target"; fi
        before=$(snapshot "$dest")
        out=$("$helper" "$TREE" "$target" 2>&1) && status=0 || status=$?
        [[ $kind == link ]] && rm -f -- "$target"
        if [[ $status -eq 0 || $out != *refused* ]]; then
            fail "$name/docs-example.sh into $kind folder: exit $status, output: ${out//$'\n'/ | }"
        elif [[ $(snapshot "$dest") != "$before" ]]; then
            fail "$name/docs-example.sh into $kind folder: the folder changed"
        else
            pass "$name/docs-example.sh refuses $kind folder and leaves its files"
        fi
    done
done
refuses "run of a decoy consumer" run @DECOY@
refuses "warnings of a decoy project" warnings @DECOY@/Consumer.csproj
refuses "warnings of a project that climbs out with .." warnings "$TREE/../../../@DECOYNAME@/Consumer.csproj"
refuses "benchmark of a decoy tree" benchmark @DECOY@ "$SCRATCH" IncludeStep
refuses "compare with a decoy base tree" benchmark compare @DECOY@ "$TREE" "$SCRATCH" IncludeStep
refuses "compare with a decoy branch tree" benchmark compare "$TREE" @DECOY@ "$SCRATCH" IncludeStep

EFCORE=$("$V" efcore-consumer "$TREE" guards-efcore)
if [[ -n $EFCORE && -f $EFCORE/Consumer.csproj ]] && ! grep -q '@[A-Z]*@' "$EFCORE/Consumer.csproj" \
    && grep -q 'Include="Microsoft.EntityFrameworkCore.SqlServer" Version="[0-9]' "$EFCORE/Consumer.csproj" \
    && grep -qF "<TargetFramework>$DEFAULT_FRAMEWORK</TargetFramework>" "$EFCORE/Consumer.csproj" \
    && grep -q '<ProjectReference Include="[^"]*EntityFrameworkCore.csproj" />' "$EFCORE/Consumer.csproj" \
    && [[ ! -e $EFCORE/NuGet.config ]]; then
    pass "efcore-consumer makes $EFCORE for $DEFAULT_FRAMEWORK, referencing the provider project, with the tree's SQL Server provider version"
else
    fail "efcore-consumer made no project from $TREE, or left a placeholder in '$EFCORE/Consumer.csproj'"
fi
out=$("$V" replace-sources "$EFCORE" "$SOURCES/notes.txt" 2>&1) && status=0 || status=$?
if [[ $status -ne 0 && $out == *refused* && -f $EFCORE/Program.cs ]]; then
    pass "replace-sources refuses a source that isn't a .cs file before it deletes anything"
else
    fail "replace-sources with notes.txt: exit $status, Program.cs left: $([[ -f $EFCORE/Program.cs ]] && echo yes || echo no), output: ${out//$'\n'/ | }"
fi
cp "$EFCORE/Program.cs" "$SOURCES/Program.cs"
if "$V" replace-sources "$EFCORE" "$SOURCES/Replacement.cs" "$EFCORE/Program.cs" >/dev/null \
    && [[ $(cd "$EFCORE" && ls *.cs | tr '\n' ' ') == "Program.cs Replacement.cs " ]] && cmp -s "$EFCORE/Program.cs" "$SOURCES/Program.cs" \
    && [[ -f $EFCORE/Consumer.csproj && -z $(find "$EFCORE" -maxdepth 1 -name '.replace-sources.*') ]]; then
    pass "replace-sources replaces a consumer's .cs files, a source inside the consumer included, and keeps its project"
else
    fail "replace-sources into $EFCORE left: $(cd "$EFCORE" && ls -A | tr '\n' ' ')"
fi
if [[ -n $EFCORE ]] && "$V" cleanup "$EFCORE" >/dev/null && [[ ! -e $EFCORE ]]; then
    pass "cleanup removes the consumer it made"
else
    fail "cleanup didn't remove the consumer '$EFCORE'"
fi

new_decoy
ln -s "${DECOYS[-1]}" "$SCRATCH/consumers/link"
before=$(snapshot "${DECOYS[-1]}")
out=$("$V" cleanup 2>&1) && status=0 || status=$?
if [[ $status -ne 0 && $out == *refused* && ! -e $TREE && $(snapshot "${DECOYS[-1]}") == "$before" ]]; then
    pass "cleanup of everything removes the tree and refuses the link"
else
    fail "cleanup of everything: exit $status, tree left: $([[ -e $TREE ]] && echo yes || echo no), output: ${out//$'\n'/ | }"
fi

# A tree older than a day goes when the next folder is made, so a consumer from it is refused rather than left
# pointing at nothing.
TREE=$("$V" tree HEAD)
touch -d '2 days ago' "$TREE/.verify-made"
out=$("$V" efcore-consumer "$TREE" aged 2>&1) && status=0 || status=$?
if [[ $status -ne 0 && $out == *refused* && ! -e $TREE && ! -e $SCRATCH/consumers/aged ]]; then
    pass "efcore-consumer from a tree the day-old cleanup removed"
else
    fail "efcore-consumer from a day-old tree: exit $status, consumer made: $([[ -e $SCRATCH/consumers/aged ]] && echo yes || echo no), output: ${out//$'\n'/ | }"
fi

# Two separate checkouts must default to distinct scratch roots so bare `verify cleanup` in one
# preserves the other's trees and consumers (retro pick from 2026-11-27-groupby-paging-distinct).
REPO_ROOT=$(git -C "$HERE" rev-parse --show-toplevel)
CLONE_A=$(mktemp -d /tmp/verify-specification-clone-a.XXXXXX)
CLONE_B=$(mktemp -d /tmp/verify-specification-clone-b.XXXXXX)
DECOYS+=("$CLONE_A" "$CLONE_B")
git clone -q --shared "$REPO_ROOT" "$CLONE_A"
git clone -q --shared "$REPO_ROOT" "$CLONE_B"
cp "$V" "$CLONE_A/.agents/skills/verify-specification/bin/verify"
cp "$V" "$CLONE_B/.agents/skills/verify-specification/bin/verify"
cp "$(dirname "$V")/isolated-nuget.sh" "$CLONE_A/.agents/skills/verify-specification/bin/isolated-nuget.sh"
cp "$(dirname "$V")/isolated-nuget.sh" "$CLONE_B/.agents/skills/verify-specification/bin/isolated-nuget.sh"
VA="$CLONE_A/.agents/skills/verify-specification/bin/verify"
VB="$CLONE_B/.agents/skills/verify-specification/bin/verify"
TREE_A=$(env -u VERIFY_SPECIFICATION_SCRATCH "$VA" tree HEAD)
CONSUMER_A=$(env -u VERIFY_SPECIFICATION_SCRATCH "$VA" efcore-consumer "$TREE_A" iso-a)
TREE_B=$(env -u VERIFY_SPECIFICATION_SCRATCH "$VB" tree HEAD)
ROOT_A=$(dirname "$(dirname "$TREE_A")")
ROOT_B=$(dirname "$(dirname "$TREE_B")")
env -u VERIFY_SPECIFICATION_SCRATCH "$VB" cleanup >/dev/null
if [[ $ROOT_A != "$ROOT_B" && ! -e $TREE_B && -d $TREE_A && -f $CONSUMER_A/Consumer.csproj ]]; then
    pass "default scratch root isolates two checkouts across cleanup ($ROOT_A vs $ROOT_B)"
else
    fail "two-checkout isolation failed: ROOT_A=$ROOT_A ROOT_B=$ROOT_B TREE_B_exists=$([[ -e $TREE_B ]] && echo yes || echo no) TREE_A_exists=$([[ -d $TREE_A ]] && echo yes || echo no) CONSUMER_A_exists=$([[ -f $CONSUMER_A/Consumer.csproj ]] && echo yes || echo no)"
fi
env -u VERIFY_SPECIFICATION_SCRATCH "$VA" cleanup >/dev/null 2>&1 || true

# An ambient NUGET_PACKAGES must not override a package consumer's isolated packages/ folder:
# pre-seed a decoy NUGET_PACKAGES with a poisoned 11.0.0 OpenSpecification package (missing its analyzer)
# and confirm `verify build` ignores the decoy cache, restores the fresh package into the consumer's packages/,
# emits OSPEC001 transitively, and writes nothing into the decoy folder (retro pick from #186).
PKG_TREE=$("$V" tree HEAD)
PACK_ERR=$(mktemp /tmp/verify-specification-pack-err.XXXXXX)
DECOYS+=("$PACK_ERR")
if PACK_OUT=$(set -o pipefail; "$V" pack "$PKG_TREE" 2>"$PACK_ERR"); then
    PACK_LINES=$(printf '%s\n' "$PACK_OUT" | wc -l)
    if [[ $PACK_LINES -eq 1 && $PACK_OUT == "$PKG_TREE/feed" ]] \
        && grep -q '^OpenSpecification\.[0-9].*\.nupkg$' "$PACK_ERR" \
        && grep -q '^OpenSpecification\.EntityFrameworkCore\.[0-9].*\.nupkg$' "$PACK_ERR"; then
        pass "verify pack prints only the feed path on stdout under pipefail and lists packages on stderr"
    else
        fail "verify pack stdout/stderr contract: lines=$PACK_LINES stdout='${PACK_OUT//$'\n'/ | }' stderr='$(tr '\n' '|' < "$PACK_ERR")'"
    fi
    DECOY_NUGET=$(mktemp -d /tmp/verify-specification-nuget-decoy.XXXXXX)
    PKG_SRC=$(mktemp -d /tmp/verify-specification-nuget-src.XXXXXX)
    DECOYS+=("$DECOY_NUGET" "$PKG_SRC")
    cat > "$PKG_SRC/MissingSelector.cs" <<'CS'
using OpenSpecification;
public sealed class NugetIsoItem { public int Id { get; set; } }
public sealed class MissingSelectorSpec : Specification<NugetIsoItem, string>
{
    public MissingSelectorSpec() { Query.Where(x => x.Id > 0); }
}
public static class Program { public static void Main() { } }
CS
    CORE_NUPKG=$(find "$PKG_TREE/feed" -maxdepth 1 -name 'OpenSpecification.[0-9]*.nupkg' -print -quit)
    CORE_VER=$(basename "$CORE_NUPKG" .nupkg)
    CORE_VER=${CORE_VER#OpenSpecification.}
    POISON_DIR="$DECOY_NUGET/openspecification/$CORE_VER"
    mkdir -p "$POISON_DIR"
    unzip -q "$CORE_NUPKG" -d "$POISON_DIR"
    rm -rf -- "$POISON_DIR/analyzers"
    cp "$CORE_NUPKG" "$POISON_DIR/openspecification.$CORE_VER.nupkg"
    printf '{"version":2,"contentHash":"poison","source":"%s"}\n' "$PKG_TREE/feed" > "$POISON_DIR/.nupkg.metadata"

    PKG_CONSUMER=$("$V" efcore-consumer --package "$PKG_TREE" guards-nuget-iso)
    "$V" replace-sources "$PKG_CONSUMER" "$PKG_SRC/MissingSelector.cs" >/dev/null
    build_out=$(NUGET_PACKAGES="$DECOY_NUGET" "$V" build "$PKG_CONSUMER" 2>&1) && build_status=0 || build_status=$?
    if [[ $build_status -eq 0 && $build_out == *OSPEC001* \
        && -f "$PKG_CONSUMER/packages/openspecification/$CORE_VER/analyzers/dotnet/cs/OpenSpecification.Analyzers.dll" \
        && ! -e "$DECOY_NUGET/openspecification.entityframeworkcore" ]]; then
        pass "ambient NUGET_PACKAGES cannot poison a package consumer's isolated restore (OSPEC001 fired from fresh pack)"
    else
        fail "ambient NUGET_PACKAGES bypassed isolated restore: exit=$build_status has_ospec=$([[ $build_out == *OSPEC001* ]] && echo yes || echo no) isolated_analyzer=$([[ -f $PKG_CONSUMER/packages/openspecification/$CORE_VER/analyzers/dotnet/cs/OpenSpecification.Analyzers.dll ]] && echo yes || echo no) decoy_polluted=$([[ -e $DECOY_NUGET/openspecification.entityframeworkcore ]] && echo yes || echo no)"
    fi
    "$V" cleanup "$PKG_CONSUMER" "$PKG_TREE" >/dev/null 2>&1 || true
else
    fail "verify pack failed while setting up NUGET_PACKAGES isolation test"
fi

exit $failed
