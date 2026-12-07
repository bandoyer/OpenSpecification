#!/usr/bin/env bash
# Copies the in-memory inline example from a tree's docs/usage/create-specifications.md into a consumer, so the consumer
# builds and runs the page as written: its fourth ```csharp block becomes Program.cs, after `using OpenSpecification;`
# and before the Customer record the page's prose declares. The file is written to a staging folder and handed to
# `verify replace-sources`, which refuses any folder but a consumer bin/verify made.
# Usage: docs-example.sh <tree> <consumer>
set -euo pipefail
tree=$1 consumer=$2
verify=$(dirname "$(realpath "${BASH_SOURCE[0]}")")/../bin/verify
page="$tree/docs/usage/create-specifications.md"
block() {
  awk -v want="$1" '/^```csharp$/ { n++; inside = (n == want); next } /^```$/ { inside = 0; next } inside' "$page"
}
record=$(grep -o 'public record Customer([^`]*;' "$page" | head -1)
example=$(block 4)
[[ -n $record && -n $example ]] || { echo "docs-example: no inline example or Customer record in $page" >&2; exit 1; }
staging=$(mktemp -d)
trap 'rm -rf -- "$staging"' EXIT
{ echo "using OpenSpecification;"; echo; echo "$example"; echo; echo "$record"; } > "$staging/Program.cs"
"$verify" replace-sources "$consumer" "$staging/Program.cs" >/dev/null
echo "docs-example: Program.cs $(wc -l < "$staging/Program.cs") lines"
