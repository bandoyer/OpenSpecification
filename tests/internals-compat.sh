#!/usr/bin/env bash
# Verifies binary compatibility of OpenSpecification's InternalsVisibleTo surface against every
# released v12.* tag of OpenSpecification.EntityFrameworkCore on net10.0 and net11.0.
#
# OpenSpecification.EntityFrameworkCore 12.0.0 declares a minimum dependency on OpenSpecification
# (>= 12.0.0), so a consumer can upgrade OpenSpecification independently while still running an
# older EF Core provider binary. EnablePackageValidation only checks public API; this script builds
# each v12.* tag's OpenSpecification.EntityFrameworkCore assembly and resolves every compiled type
# and member reference it makes into OpenSpecification against the target OpenSpecification assembly
# using System.Reflection.Metadata (catching signature/arity changes, optional parameters, removed
# internal members, and dropped InternalsVisibleTo attributes).
#
# Usage:
#   tests/internals-compat.sh [--core-ref <git-ref>] [--tag <tag>]...
set -euo pipefail

export MSBUILDDISABLENODEREUSE=1
export DOTNET_CLI_USE_MSBUILD_SERVER=0
export UseSharedCompilation=false
export DOTNET_NOLOGO=1

root=$(cd "$(dirname "$0")/.." && pwd)

usage() {
  cat <<'EOF'
Usage:
  tests/internals-compat.sh [--core-ref <git-ref>] [--tag <tag>]...

Options:
  --core-ref <ref>   Build OpenSpecification from <ref> via git archive instead of the working tree
  --tag <tag>        Check a specific baseline tag (repeatable; default: all v12.* tags)
  -h, --help         Show this help
EOF
}

core_ref=""
tags=()
while [[ $# -gt 0 ]]; do
  case "$1" in
    -h|--help)
      usage
      exit 0
      ;;
    --core-ref)
      if [[ $# -lt 2 || -z $2 ]]; then
        echo "error: --core-ref requires a git ref" >&2
        exit 2
      fi
      core_ref="$2"
      shift 2
      ;;
    --tag)
      if [[ $# -lt 2 || -z $2 ]]; then
        echo "error: --tag requires a tag name" >&2
        exit 2
      fi
      tags+=("$2")
      shift 2
      ;;
    *)
      echo "error: unknown argument: $1" >&2
      usage >&2
      exit 2
      ;;
  esac
done

if [[ ${#tags[@]} -eq 0 ]]; then
  mapfile -t tags < <(git -C "$root" tag -l 'v12.*' --sort=v:refname)
fi

if [[ ${#tags[@]} -eq 0 ]]; then
  echo "FAIL: no v12.* tags found in $root (fetch tags before running internals-compat.sh)" >&2
  exit 2
fi

work=$(mktemp -d "${TMPDIR:-/tmp}/internals-compat.XXXXXX")
trap 'rm -rf -- "$work"' EXIT

build_flags=(--disable-build-servers -p:UseSharedCompilation=false -m:1 -c Release -tl:off -nologo)

# Build the small System.Reflection.Metadata reference checker once.
mkdir -p "$work/refcheck"
cat > "$work/refcheck/RefCheck.csproj" <<'CSPROJ'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <ManagePackageVersionsCentrally>false</ManagePackageVersionsCentrally>
    <NuGetAudit>false</NuGetAudit>
  </PropertyGroup>
</Project>
CSPROJ

cat > "$work/refcheck/Program.cs" <<'CS'
using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

if (args.Length != 3)
{
    Console.Error.WriteLine("usage: RefCheck <label> <ef-dll> <core-dll>");
    return 2;
}

var label = args[0];
using var efPe = new PEReader(File.OpenRead(args[1]));
using var corePe = new PEReader(File.OpenRead(args[2]));
var ef = efPe.GetMetadataReader();
var core = corePe.GetMetadataReader();
var efAssemblyName = ef.GetString(ef.GetAssemblyDefinition().Name);
var coreName = core.GetString(core.GetAssemblyDefinition().Name);
var provider = new Names();

var hasInternalsVisibleTo = HasInternalsVisibleTo(core, efAssemblyName);

var coreTypes = new Dictionary<string, TypeDefinitionHandle>();
foreach (var h in core.TypeDefinitions)
{
    coreTypes[Names.Def(core, h)] = h;
}

var coreMembers = new Dictionary<string, string>();
foreach (var th in core.TypeDefinitions)
{
    var td = core.GetTypeDefinition(th);
    var tn = Names.Def(core, th);
    foreach (var mh in td.GetMethods())
    {
        var md = core.GetMethodDefinition(mh);
        var key = $"{tn}::{core.GetString(md.Name)} {Fmt(md.DecodeSignature(provider, null))}";
        coreMembers[key] = (md.Attributes & MethodAttributes.MemberAccessMask).ToString();
    }
    foreach (var fh in td.GetFields())
    {
        var fd = core.GetFieldDefinition(fh);
        var key = $"{tn}::{core.GetString(fd.Name)} field {fd.DecodeSignature(provider, null)}";
        coreMembers[key] = (fd.Attributes & FieldAttributes.FieldAccessMask).ToString();
    }
}

int typeRefs = 0, typeMissing = 0, typeInaccessible = 0;
int memberRefs = 0, memberMissing = 0, memberInaccessible = 0, memberOnBase = 0;

foreach (var h in ef.TypeReferences)
{
    if (RefAssembly(ef, h) != coreName) continue;
    typeRefs++;
    var name = Names.Ref(ef, h);
    if (!coreTypes.TryGetValue(name, out var def))
    {
        typeMissing++;
        Console.WriteLine($"  MISSING TYPE {name}");
        continue;
    }

    var vis = core.GetTypeDefinition(def).Attributes & TypeAttributes.VisibilityMask;
    if (vis is TypeAttributes.NestedPrivate)
    {
        typeInaccessible++;
        Console.WriteLine($"  INACCESSIBLE TYPE {name} ({vis})");
    }
    else if (vis is TypeAttributes.NotPublic or TypeAttributes.NestedAssembly or TypeAttributes.NestedFamANDAssem
             && !hasInternalsVisibleTo)
    {
        typeInaccessible++;
        Console.WriteLine($"  INACCESSIBLE TYPE {name} ({vis}, missing InternalsVisibleTo(\"{efAssemblyName}\"))");
    }
}

foreach (var h in ef.MemberReferences)
{
    var mr = ef.GetMemberReference(h);
    var typeName = ParentCoreType(mr.Parent);
    if (typeName is null) continue;
    memberRefs++;
    var name = ef.GetString(mr.Name);
    var sig = mr.GetKind() == MemberReferenceKind.Method
        ? Fmt(mr.DecodeMethodSignature(provider, null))
        : "field " + mr.DecodeFieldSignature(provider, null);
    var key = $"{typeName}::{name} {sig}";

    if (coreMembers.TryGetValue(key, out var access))
    {
        CheckMemberAccess(key, access);
        continue;
    }

    var found = false;
    string? baseAccess = null;
    var current = typeName;
    while (!found && coreTypes.TryGetValue(current, out var cur))
    {
        var baseHandle = core.GetTypeDefinition(cur).BaseType;
        if (baseHandle.IsNil) break;
        string? baseName = baseHandle.Kind switch
        {
            HandleKind.TypeDefinition => Names.Def(core, (TypeDefinitionHandle)baseHandle),
            HandleKind.TypeSpecification => GenericDefinitionName(core, (TypeSpecificationHandle)baseHandle),
            _ => null,
        };
        if (baseName is null) break;
        if (coreMembers.TryGetValue($"{baseName}::{name} {sig}", out baseAccess))
        {
            found = true;
        }
        current = baseName;
    }

    if (found)
    {
        memberOnBase++;
        CheckMemberAccess(key, baseAccess!);
    }
    else
    {
        memberMissing++;
        Console.WriteLine($"  MISSING MEMBER {key}");
    }
}

if (typeRefs == 0 || memberRefs == 0)
{
    Console.WriteLine($"FAIL {label}: expected non-zero references into {coreName}, found {typeRefs} type refs and {memberRefs} member refs");
    return 1;
}

var failed = typeMissing + typeInaccessible + memberMissing + memberInaccessible;
var status = failed == 0 ? "ok" : "FAIL";
Console.WriteLine($"{status} {label}: {typeRefs} type refs into {coreName} ({typeMissing} missing, {typeInaccessible} inaccessible), {memberRefs} member refs ({memberMissing} missing, {memberInaccessible} inaccessible, {memberOnBase} on base)");
return failed == 0 ? 0 : 1;

void CheckMemberAccess(string key, string access)
{
    if (access is "Private" or "PrivateScope")
    {
        memberInaccessible++;
        Console.WriteLine($"  INACCESSIBLE MEMBER {key} ({access})");
    }
    else if (access is "Assembly" or "FamANDAssem" && !hasInternalsVisibleTo)
    {
        memberInaccessible++;
        Console.WriteLine($"  INACCESSIBLE MEMBER {key} ({access}, missing InternalsVisibleTo(\"{efAssemblyName}\"))");
    }
}

static bool HasInternalsVisibleTo(MetadataReader reader, string friendAssembly)
{
    foreach (var cah in reader.GetAssemblyDefinition().GetCustomAttributes())
    {
        var ca = reader.GetCustomAttribute(cah);
        var attrType = GetCustomAttributeTypeName(reader, ca.Constructor);
        if (attrType != "System.Runtime.CompilerServices.InternalsVisibleToAttribute") continue;

        var br = reader.GetBlobReader(ca.Value);
        if (br.ReadUInt16() != 0x0001) continue;
        var arg = br.ReadSerializedString();
        if (arg is null) continue;
        var comma = arg.IndexOf(',');
        var name = (comma >= 0 ? arg[..comma] : arg).Trim();
        if (string.Equals(name, friendAssembly, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
    }
    return false;
}

static string? GetCustomAttributeTypeName(MetadataReader reader, EntityHandle ctor)
{
    EntityHandle parent = ctor.Kind switch
    {
        HandleKind.MemberReference => reader.GetMemberReference((MemberReferenceHandle)ctor).Parent,
        HandleKind.MethodDefinition => reader.GetMethodDefinition((MethodDefinitionHandle)ctor).GetDeclaringType(),
        _ => default,
    };
    return parent.Kind switch
    {
        HandleKind.TypeReference => Names.Ref(reader, (TypeReferenceHandle)parent),
        HandleKind.TypeDefinition => Names.Def(reader, (TypeDefinitionHandle)parent),
        _ => null,
    };
}

string? ParentCoreType(EntityHandle parent)
{
    switch (parent.Kind)
    {
        case HandleKind.TypeReference:
            return RefAssembly(ef, (TypeReferenceHandle)parent) == coreName ? Names.Ref(ef, (TypeReferenceHandle)parent) : null;
        case HandleKind.TypeSpecification:
            var br = ef.GetBlobReader(ef.GetTypeSpecification((TypeSpecificationHandle)parent).Signature);
            if (br.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return null;
            br.ReadSignatureTypeCode();
            return ParentCoreType(br.ReadTypeHandle());
        default:
            return null;
    }
}

static string? GenericDefinitionName(MetadataReader reader, TypeSpecificationHandle handle)
{
    var br = reader.GetBlobReader(reader.GetTypeSpecification(handle).Signature);
    if (br.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return null;
    br.ReadSignatureTypeCode();
    var th = br.ReadTypeHandle();
    return th.Kind == HandleKind.TypeDefinition ? Names.Def(reader, (TypeDefinitionHandle)th) : null;
}

static string? RefAssembly(MetadataReader reader, TypeReferenceHandle handle)
{
    var scope = reader.GetTypeReference(handle).ResolutionScope;
    return scope.Kind switch
    {
        HandleKind.AssemblyReference => reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)scope).Name),
        HandleKind.TypeReference => RefAssembly(reader, (TypeReferenceHandle)scope),
        _ => null,
    };
}

static string Fmt(MethodSignature<string> s)
    => $"{(s.Header.IsInstance ? "instance" : "static")} generic{s.GenericParameterCount} {s.ReturnType}({string.Join(", ", s.ParameterTypes)})";

sealed class Names : ISignatureTypeProvider<string, object?>
{
    public static string Def(MetadataReader reader, TypeDefinitionHandle handle)
    {
        var td = reader.GetTypeDefinition(handle);
        var name = reader.GetString(td.Name);
        var declaring = td.GetDeclaringType();
        if (!declaring.IsNil) return Def(reader, declaring) + "/" + name;
        var ns = reader.GetString(td.Namespace);
        return ns.Length > 0 ? ns + "." + name : name;
    }

    public static string Ref(MetadataReader reader, TypeReferenceHandle handle)
    {
        var tr = reader.GetTypeReference(handle);
        var name = reader.GetString(tr.Name);
        if (tr.ResolutionScope.Kind == HandleKind.TypeReference) return Ref(reader, (TypeReferenceHandle)tr.ResolutionScope) + "/" + name;
        var ns = reader.GetString(tr.Namespace);
        return ns.Length > 0 ? ns + "." + name : name;
    }

    public string GetArrayType(string elementType, ArrayShape shape) => $"{elementType}[{new string(',', shape.Rank - 1)}]";
    public string GetByReferenceType(string elementType) => elementType + "&";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) => $"{genericType}<{string.Join(", ", typeArguments)}>";
    public string GetGenericMethodParameter(object? genericContext, int index) => "!!" + index;
    public string GetGenericTypeParameter(object? genericContext, int index) => "!" + index;
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => $"{unmodifiedType} {(isRequired ? "modreq" : "modopt")}({modifier})";
    public string GetPinnedType(string elementType) => elementType;
    public string GetPointerType(string elementType) => elementType + "*";
    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode.ToString();
    public string GetSZArrayType(string elementType) => elementType + "[]";
    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) => Def(reader, handle);
    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) => Ref(reader, handle);
    public string GetTypeFromSpecification(MetadataReader reader, object? genericContext, TypeSpecificationHandle handle, byte rawTypeKind)
        => reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
}
CS

dotnet build "$work/refcheck/RefCheck.csproj" "${build_flags[@]}" -o "$work/refcheck/out" > "$work/refcheck/build.log" 2>&1 \
  || { echo "FAIL: RefCheck build failed" >&2; cat "$work/refcheck/build.log" >&2; exit 2; }

core_src="$root"
core_label="working-tree ($(git -C "$root" rev-parse --short HEAD))"
if [[ -n $core_ref ]]; then
  core_sha=$(git -C "$root" rev-parse --verify "${core_ref}^{commit}" 2>/dev/null) \
    || { echo "FAIL: cannot resolve --core-ref $core_ref" >&2; exit 2; }
  core_src="$work/core-src"
  mkdir -p "$core_src"
  git -C "$root" archive "$core_sha" | tar -x -C "$core_src"
  core_label="${core_ref} (${core_sha:0:7})"
fi

frameworks=(net10.0 net11.0)
for fw in "${frameworks[@]}"; do
  dotnet build "$core_src/src/OpenSpecification/OpenSpecification.csproj" "${build_flags[@]}" -f "$fw" -o "$work/core-$fw" > "$work/core-$fw.log" 2>&1 \
    || { echo "FAIL: OpenSpecification ($core_label, $fw) build failed" >&2; cat "$work/core-$fw.log" >&2; exit 2; }
done

failed=0
for tag in "${tags[@]}"; do
  tag_sha=$(git -C "$root" rev-parse --verify "${tag}^{commit}" 2>/dev/null) \
    || { echo "FAIL: cannot resolve tag $tag" >&2; exit 2; }
  safe_tag=$(printf '%s' "$tag" | tr -c 'A-Za-z0-9._-' '-')
  tag_src="$work/tag-$safe_tag"
  mkdir -p "$tag_src"
  git -C "$root" archive "$tag_sha" | tar -x -C "$tag_src"

  for fw in "${frameworks[@]}"; do
    tag_out="$work/tag-out-$safe_tag-$fw"
    dotnet build "$tag_src/src/OpenSpecification.EntityFrameworkCore/OpenSpecification.EntityFrameworkCore.csproj" \
      "${build_flags[@]}" -p:NuGetAudit=false -f "$fw" -o "$tag_out" > "$work/tag-$safe_tag-$fw.log" 2>&1 \
      || { echo "FAIL: OpenSpecification.EntityFrameworkCore ($tag, $fw) build failed" >&2; cat "$work/tag-$safe_tag-$fw.log" >&2; exit 2; }

    ef_dll="$tag_out/OpenSpecification.EntityFrameworkCore.dll"
    tag_core_dll="$tag_out/OpenSpecification.dll"
    target_core_dll="$work/core-$fw/OpenSpecification.dll"

    dotnet "$work/refcheck/out/RefCheck.dll" "$fw EF $tag -> $tag Core (control)" "$ef_dll" "$tag_core_dll" || failed=1
    dotnet "$work/refcheck/out/RefCheck.dll" "$fw EF $tag -> $core_label Core" "$ef_dll" "$target_core_dll" || failed=1
  done
done

exit "$failed"
