#!/usr/bin/env bash
# Copies the handler example from a tree's docs/usage/test-handlers-with-inmemoryrepository.md into a consumer, so the
# consumer builds and runs the page as written: its second ```csharp block (Order, UnpaidOrdersSpec and the handler)
# becomes Orders.cs, and its fourth (the console Program.cs) replaces the consumer's code.
# Usage: docs-example.sh <tree> <consumer>
set -euo pipefail
tree=$1 consumer=$2
page="$tree/docs/usage/test-handlers-with-inmemoryrepository.md"
block() {
  awk -v want="$1" '/^```csharp$/ { n++; inside = (n == want); next } /^```$/ { inside = 0; next } inside' "$page"
}
rm -f "$consumer"/*.cs
block 2 > "$consumer/Orders.cs"
block 4 > "$consumer/Program.cs"
[[ -s $consumer/Orders.cs && -s $consumer/Program.cs ]] || { echo "docs-example: no example blocks in $page" >&2; exit 1; }
echo "docs-example: Orders.cs $(wc -l < "$consumer/Orders.cs") lines, Program.cs $(wc -l < "$consumer/Program.cs") lines"
