#!/usr/bin/env bash
# Checks what the packages ship. Run it after `dotnet build ci.slnf --configuration Release`, since it packs with
# --no-build. Each packable project under src/ must pack a package whose lib/<framework>/ folders hold only the
# assembly and its .xml docs, each package must carry readme-nuget.md at its root as its NuGet readme,
# OpenSpecification's package must carry OpenSpecification.Analyzers under analyzers/dotnet/cs/ and no other package an
# analyzer, OpenSpecification.EntityFrameworkCore must declare an exact same-version dependency on OpenSpecification on
# every target framework it ships, and no project's Release build may write a runtimeconfig.json, which only an app's
# host reads.
set -euo pipefail

# Disable MSBuild node reuse / build servers so packing into a private TMPDIR (e.g. inside a bwrap sandbox)
# cannot hand work to a lingering MSBuild worker in another mount namespace.
export MSBUILDDISABLENODEREUSE=1
export DOTNET_CLI_USE_MSBUILD_SERVER=0
export UseSharedCompilation=false

root=$(cd "$(dirname "$0")/.." && pwd)
# shellcheck source=../.agents/skills/verify-specification/bin/isolated-nuget.sh
source "$root/.agents/skills/verify-specification/bin/isolated-nuget.sh"
feed=$(mktemp -d "${TMPDIR:-/tmp}/package-contents.XXXXXX")
trap 'rm -rf -- "$feed"' EXIT

dotnet pack "$root/ci.slnf" --configuration Release --no-build --disable-build-servers -p:UseSharedCompilation=false --output "$feed" -nologo -tl:off > "$feed/pack.log" 2>&1 \
  || { cat "$feed/pack.log"; echo "FAIL: dotnet pack failed; build ci.slnf in Release first"; exit 1; }

failed=0
missing_package=0

# Each packable project under src/ packs a package with a lib/<framework>/ folder for each framework its
# TargetFrameworks names, and no other, and each folder holds only <id>.dll and <id>.xml. OpenSpecification.Analyzers
# isn't packable: OpenSpecification's package carries it.
lib_folders_hold_only_assembly_and_docs() {
  local project id nupkg frameworks expected_folders folders folder actual expected
  for project in "$root"/src/*/*.csproj; do
    id=$(basename "$project" .csproj)
    if [[ $(dotnet msbuild "$project" -nr:false -getProperty:IsPackable -nologo) == false ]]; then
      echo "ok $id isn't packable"; continue
    fi
    nupkg=$(find "$feed" -maxdepth 1 -name "$id.[0-9]*.nupkg" -print -quit)
    if [[ -z $nupkg ]]; then
      echo "FAIL $id: no package"; failed=1; missing_package=1; continue
    fi
    frameworks=$(dotnet msbuild "$project" -nr:false -getProperty:TargetFrameworks -nologo)
    expected_folders=$(tr ';' '\n' <<< "$frameworks" | sed -n 's|^ *\([^ ]\{1,\}\) *$|lib/\1|p' | sort -u)
    if [[ -z $expected_folders ]]; then
      echo "FAIL $id: its project names no TargetFrameworks"; failed=1; continue
    fi
    folders=$(unzip -Z1 "$nupkg" | sed -n 's|^\(lib/[^/]*\)/.*|\1|p' | sort -u)
    for folder in $(comm -13 <(echo "$expected_folders") <(echo "$folders")); do
      echo "FAIL $id has $folder, which its TargetFrameworks don't name"; failed=1
    done
    for folder in $expected_folders; do
      actual=$(unzip -Z1 "$nupkg" | grep "^$folder/" | sort || true)
      expected=$(printf '%s\n' "$folder/$id.dll" "$folder/$id.xml")
      if [[ $actual == "$expected" ]]; then
        echo "ok $id $folder"
      else
        echo "FAIL $id $folder holds:" ${actual:-nothing}; failed=1
      fi
    done
  done
}

# OpenSpecification's package holds the analyzer at analyzers/dotnet/cs/OpenSpecification.Analyzers.dll and no other
# analyzer file, and no package's nuspec depends on Microsoft.CodeAnalysis, which the analyzer builds against but the
# compiler loading it provides. The EF Core provider's package ships no analyzer of its own; its dependency on
# OpenSpecification must not exclude analyzers, or a project referencing only the provider would miss them.
analyzer_ships_only_in_core_package() {
  local nupkg id actual expected
  for nupkg in "$feed"/*.nupkg; do
    id=$(basename "$nupkg" | sed 's/\.[0-9].*//')
    actual=$(unzip -Z1 "$nupkg" | grep '^analyzers/' | sort || true)
    expected=""
    [[ $id == OpenSpecification ]] && expected="analyzers/dotnet/cs/OpenSpecification.Analyzers.dll"
    if [[ $actual == "$expected" ]]; then
      echo "ok $id analyzers: ${actual:-none}"
    else
      echo "FAIL $id analyzers hold:" ${actual:-nothing} "; expected:" ${expected:-nothing}; failed=1
    fi
    if unzip -p "$nupkg" '*.nuspec' | grep -q 'Microsoft\.CodeAnalysis'; then
      echo "FAIL $id's nuspec depends on Microsoft.CodeAnalysis"; failed=1
    fi
    if unzip -p "$nupkg" '*.nuspec' | grep -E 'id="OpenSpecification"' | grep -q 'exclude="[^"]*Analyzers'; then
      echo "FAIL $id's dependency on OpenSpecification excludes its analyzers"; failed=1
    fi
  done
}

# Each package carries the repository's readme-nuget.md at its root, and its nuspec names it as the readme, so NuGet
# and an agent reading ~/.nuget/packages/<id>/<version>/ see the same quick reference.
package_carries_readme() {
  local nupkg id
  for nupkg in "$feed"/*.nupkg; do
    id=$(basename "$nupkg" | sed 's/\.[0-9].*//')
    if ! unzip -p "$nupkg" readme-nuget.md 2>/dev/null | cmp -s - "$root/readme-nuget.md"; then
      echo "FAIL $id doesn't carry the repository's readme-nuget.md at its root"; failed=1
    elif ! unzip -p "$nupkg" '*.nuspec' | grep -q '<readme>readme-nuget.md</readme>'; then
      echo "FAIL $id's nuspec doesn't name readme-nuget.md as its readme"; failed=1
    else
      echo "ok $id readme: readme-nuget.md"
    fi
  done
}

# Each package carries clean NuGet metadata: non-empty, non-default <description>, no ignored <Summary> in its project
# file or <summary> in its nuspec, and non-empty <tags> with no duplicate tokens (spaces inside <PackageTags> split into
# repeated words in the packed nuspec).
package_metadata_is_clean() {
  local project nupkg id nuspec tags dupes desc
  for project in "$root"/src/*/*.csproj; do
    id=$(basename "$project" .csproj)
    if [[ $(dotnet msbuild "$project" -nr:false -getProperty:IsPackable -nologo) == false ]]; then
      continue
    fi
    if grep -q '<Summary>' "$project"; then
      echo "FAIL $id's project file contains an ignored <Summary> element"; failed=1
    fi
  done
  for nupkg in "$feed"/*.nupkg; do
    id=$(basename "$nupkg" | sed 's/\.[0-9].*//')
    nuspec=$(unzip -p "$nupkg" '*.nuspec')
    if grep -q '<summary>' <<< "$nuspec"; then
      echo "FAIL $id's nuspec contains an ignored <summary> element"; failed=1
    fi
    desc=$(tr '\n' ' ' <<< "$nuspec" | sed -nE 's|.*<description>([^<]*)</description>.*|\1|p' | sed 's/^[[:space:]]*//; s/[[:space:]]*$//')
    if [[ -z $desc || $desc == 'Package Description' ]]; then
      echo "FAIL $id's nuspec has an empty, missing, or default <description> ($desc)"; failed=1
    fi
    tags=$(tr '\n' ' ' <<< "$nuspec" | sed -nE 's|.*<tags>([^<]*)</tags>.*|\1|p')
    if [[ -z ${tags//[[:space:]]/} ]]; then
      echo "FAIL $id's nuspec has empty or missing <tags>"; failed=1
      continue
    fi
    dupes=$(tr ' ;,\t\r\n' '\n' <<< "$tags" | grep -v '^$' | sort | uniq -d | paste -sd, -)
    if [[ -n $dupes ]]; then
      echo "FAIL $id's nuspec <tags> has duplicate tokens ($dupes): $tags"; failed=1
    else
      echo "ok $id metadata: unique tags ($tags)"
    fi
  done
}

# No project's Release build writes a runtimeconfig.json.
release_build_writes_no_runtimeconfig() {
  local file
  while IFS= read -r file; do
    echo "FAIL the Release build wrote ${file#"$root"/}"; failed=1
  done < <(find "$root"/src/*/bin/Release -name '*.runtimeconfig.json')
}

# Compare the provider's actual NuGet dependency in each framework with the Core package we just built.
efcore_pins_exact_core_version() {
  python3 - "$feed" "$1" <<'PYTHON' || failed=1
from pathlib import Path
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile

feed = Path(sys.argv[1])
frameworks = sys.argv[2].split(";")

def metadata(package):
    path, = feed.glob(f"{package}.[0-9]*.nupkg")
    with ZipFile(path) as archive:
        return ET.fromstring(archive.read(f"{package}.nuspec")).find("{*}metadata")

core = metadata("OpenSpecification").findtext("{*}version")
provider = metadata("OpenSpecification.EntityFrameworkCore")
if not core or core != provider.findtext("{*}version"):
    sys.exit("FAIL Core and EF Core package versions must match")

expected = sorted((tfm, f"[{core}]") for tfm in frameworks)
actual = sorted(
    (group.get("targetFramework", ""), dep.get("version", ""))
    for group in provider.findall("{*}dependencies/{*}group")
    for dep in group.findall("{*}dependency[@id='OpenSpecification']")
)
if actual != expected:
    sys.exit(f"FAIL EF Core dependencies on OpenSpecification: expected {expected}, found {actual}")
print(f"ok EF Core requires OpenSpecification [{core}] on {', '.join(frameworks)}")
PYTHON
}

# A consumer referencing only the packed OpenSpecification.EntityFrameworkCore .nupkg must receive
# OpenSpecification.Analyzers transitively and emit OSPEC001 on a projection spec without a selector, while a valid
# projection spec stays quiet, on every target framework the provider ships.
check_packed_efcore() {
  local efcore_nupkg version frameworks smoke tfm log
  efcore_nupkg=$(find "$feed" -maxdepth 1 -name 'OpenSpecification.EntityFrameworkCore.[0-9]*.nupkg' -print -quit)
  if [[ -z $efcore_nupkg ]]; then
    echo "FAIL transitive analyzer smoke: no OpenSpecification.EntityFrameworkCore package"; failed=1; return
  fi
  version=$(basename "$efcore_nupkg" .nupkg)
  version=${version#OpenSpecification.EntityFrameworkCore.}
  frameworks=$(dotnet msbuild "$root/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj" -nr:false -getProperty:TargetFrameworks -nologo)

  efcore_pins_exact_core_version "$frameworks"

  smoke="$feed/analyzer-smoke"
  mkdir -p "$smoke"
  write_isolated_nuget_config "$smoke" "$feed"
  cat > "$smoke/Consumer.csproj" <<EOF
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>$frameworks</TargetFrameworks>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="OpenSpecification.EntityFrameworkCore" Version="$version" />
  </ItemGroup>
</Project>
EOF
  cat > "$smoke/Specs.cs" <<'EOF'
using OpenSpecification;

public sealed class SmokeItem
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
}

public sealed class MissingSelectorSpec : Specification<SmokeItem, string>
{
    public MissingSelectorSpec()
    {
        Query.Where(x => x.Id > 0);
    }
}

public sealed class ValidSelectorSpec : Specification<SmokeItem, string>
{
    public ValidSelectorSpec()
    {
        Query.Where(x => x.Id > 0).Select(x => x.Name);
    }
}
EOF

  for tfm in $(tr ';' '\n' <<< "$frameworks" | sed -n 's|^ *\([^ ]\{1,\}\) *$|\1|p'); do
    log="$smoke/build-$tfm.log"
    if ! run_with_isolated_nuget "$smoke" dotnet build "$smoke/Consumer.csproj" -c Release -f "$tfm" --no-incremental --disable-build-servers -p:UseSharedCompilation=false -nologo -tl:off > "$log" 2>&1; then
      echo "FAIL OpenSpecification.EntityFrameworkCore $tfm transitive analyzer smoke build failed:"
      cat "$log"
      failed=1
      continue
    fi
    if ! grep -Eq 'warning OSPEC001:.*MissingSelectorSpec' "$log"; then
      echo "FAIL OpenSpecification.EntityFrameworkCore $tfm did not emit transitive warning OSPEC001 on MissingSelectorSpec:"
      cat "$log"
      failed=1
    elif grep -Eq 'warning OSPEC001:.*ValidSelectorSpec' "$log"; then
      echo "FAIL OpenSpecification.EntityFrameworkCore $tfm emitted unexpected OSPEC001 on ValidSelectorSpec:"
      cat "$log"
      failed=1
    else
      echo "ok OpenSpecification.EntityFrameworkCore $tfm transitive analyzer: OSPEC001 fired on MissingSelectorSpec"
    fi
  done
}

# Print pack diagnostics before the EXIT trap deletes $feed when any package is missing.
dump_missing_package_diagnostics() {
  echo "=== missing-package diagnostics ==="
  echo "dotnet: $(command -v dotnet || echo missing) ($(dotnet --version 2>&1 || true))"
  echo "TMPDIR: ${TMPDIR:-<unset>}"
  echo "feed: $feed"
  echo "--- feed contents ---"
  ls -la "$feed" 2>&1 || true
  echo "--- pack.log ---"
  cat "$feed/pack.log" 2>&1 || true
}

lib_folders_hold_only_assembly_and_docs
analyzer_ships_only_in_core_package
package_carries_readme
package_metadata_is_clean
if (( missing_package )); then
  dump_missing_package_diagnostics
else
  check_packed_efcore
fi
release_build_writes_no_runtimeconfig
exit $failed
