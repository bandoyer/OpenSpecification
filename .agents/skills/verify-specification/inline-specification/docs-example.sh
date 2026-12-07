#!/usr/bin/env bash
# Copies the in-memory inline example from a tree's docs/usage/create-specifications.md into a consumer, so the consumer
# builds and runs the page as written: its fourth ```csharp block becomes Program.cs, after `using OpenSpecification;`
# and before the Customer record the page's prose declares.
# Usage: docs-example.sh <tree> <consumer>
set -euo pipefail
tree=$1 consumer=$2
page="$tree/docs/usage/create-specifications.md"
block() {
  awk -v want="$1" '/^```csharp$/ { n++; inside = (n == want); next } /^```$/ { inside = 0; next } inside' "$page"
}
record=$(grep -o 'public record Customer([^`]*;' "$page" | head -1)
example=$(block 4)
[[ -n $record && -n $example ]] || { echo "docs-example: no inline example or Customer record in $page" >&2; exit 1; }
# It replaces the consumer's code, so it writes only into a consumer bin/verify made.
[[ -f $consumer/.verify-made ]] || { echo "docs-example: $consumer isn't a consumer made by bin/verify; refusing to replace its .cs files" >&2; exit 1; }
rm -f "$consumer"/*.cs
{ echo "using OpenSpecification;"; echo; echo "$example"; echo; echo "$record"; } > "$consumer/Program.cs"
echo "docs-example: Program.cs $(wc -l < "$consumer/Program.cs") lines"
