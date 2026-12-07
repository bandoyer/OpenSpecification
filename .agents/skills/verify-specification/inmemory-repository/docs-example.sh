#!/usr/bin/env bash
# Copies the handler example from a tree's docs/usage/test-handlers-with-inmemoryrepository.md into a consumer, so the
# consumer builds and runs the page as written: its second ```csharp block (Order, UnpaidOrdersSpec and the handler)
# becomes Orders.cs, and its fourth (the console Program.cs) replaces the consumer's code. The files are written to a
# staging folder and handed to `verify replace-sources`, which refuses any folder but a consumer bin/verify made.
# Usage: docs-example.sh <tree> <consumer>
set -euo pipefail
tree=$1 consumer=$2
verify=$(dirname "$(realpath "${BASH_SOURCE[0]}")")/../bin/verify
page="$tree/docs/usage/test-handlers-with-inmemoryrepository.md"
block() {
  awk -v want="$1" '/^```csharp$/ { n++; inside = (n == want); next } /^```$/ { inside = 0; next } inside' "$page"
}
staging=$(mktemp -d)
trap 'rm -rf -- "$staging"' EXIT
block 2 > "$staging/Orders.cs"
block 4 > "$staging/Program.cs"
[[ -s $staging/Orders.cs && -s $staging/Program.cs ]] || { echo "docs-example: no example blocks in $page" >&2; exit 1; }
"$verify" replace-sources "$consumer" "$staging/Orders.cs" "$staging/Program.cs" >/dev/null
echo "docs-example: Orders.cs $(wc -l < "$staging/Orders.cs") lines, Program.cs $(wc -l < "$staging/Program.cs") lines"
