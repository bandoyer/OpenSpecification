#!/usr/bin/env bash
# Copies every ```csharp block of one agent-facing doc in a tree (readme-nuget.md or skills/openspecification/SKILL.md)
# into a consumer, one file per block beside Model.cs, so `verify build` compiles the doc's examples as written.
# A block whose first line after its using directives and comments declares a type, an attribute or a namespace
# is a file of its own. Any other block is statements: its using directives move to the file's top and
# its body goes into a method whose parameters are the names the docs use without declaring them:
#   AppDbContext dbContext, IRepositoryBase<Customer> repository, IUnitOfWork unitOfWork,
#   List<Customer> customers, IPagingFilter filter, CancellationToken cancellationToken
# Blocks fenced as anything but ```csharp, such as the pitfalls' "don't" lines, are not copied. The files are written
# to a staging folder and handed to `verify replace-sources`, which refuses any folder but a consumer bin/verify made.
# Usage: docs-example.sh <tree> <consumer> [<doc path inside the tree>, default readme-nuget.md]
set -euo pipefail
tree=$1 consumer=$2 doc=${3:-readme-nuget.md}
here=$(dirname "$(realpath "${BASH_SOURCE[0]}")")
verify=$here/../bin/verify
page="$tree/$doc"
[[ -f $page ]] || { echo "docs-example: no $doc in $tree" >&2; exit 1; }
staging=$(mktemp -d)
trap 'rm -rf -- "$staging"' EXIT

awk -v out="$staging/block" '
  /^```csharp[[:space:]]*$/ { n++; inside = 1; file = sprintf("%s%02d.txt", out, n); printf "" > file; next }
  inside && /^```[[:space:]]*$/ { inside = 0; close(file); next }
  inside { print > file }
' "$page"

shopt -s nullglob
blocks=("$staging"/block*.txt)
(( ${#blocks[@]} > 0 )) || { echo "docs-example: no csharp block in $doc" >&2; exit 1; }

using_re='^using (static )?[A-Za-z_][A-Za-z0-9_.]*( = [A-Za-z_][A-Za-z0-9_.<>, ]*)?;[[:space:]]*$'
decl_re='^(namespace |public |internal |file |sealed |abstract |static |partial |record |class |interface |enum |\[)'
declarations=0 statements=0
for block in "${blocks[@]}"; do
  n=$(basename "$block" .txt); n=${n#block}
  first=$(grep -Ev "$using_re|^[[:space:]]*$|^[[:space:]]*//" "$block" | head -1 || true)
  target="$staging/Example$n.cs"
  if [[ $first =~ $decl_re ]]; then
    { echo "// $doc, csharp block $n"; cat "$block"; } > "$target"
    declarations=$((declarations + 1))
  else
    {
      echo "// $doc, csharp block $n"
      echo "#pragma warning disable CS0105, CS0168, CS0219, CS1998, CS8321"
      echo "using OpenSpecification;"
      echo "using OpenSpecification.Paging;"
      grep -E "$using_re" "$block" || true
      echo
      echo "file static class Example$n"
      echo "{"
      echo "    public static async Task Run(AppDbContext dbContext, IRepositoryBase<Customer> repository, IUnitOfWork unitOfWork,"
      echo "        List<Customer> customers, IPagingFilter filter, CancellationToken cancellationToken)"
      echo "    {"
      grep -Ev "$using_re" "$block" | sed 's/^/        /'
      echo "    }"
      echo "}"
    } > "$target"
    statements=$((statements + 1))
  fi
done
cp "$here/Model.cs" "$staging/Model.cs"
"$verify" replace-sources "$consumer" "$staging"/*.cs >/dev/null
echo "docs-example: $doc: $((declarations + statements)) csharp blocks ($declarations declaration files, $statements statement blocks)"
