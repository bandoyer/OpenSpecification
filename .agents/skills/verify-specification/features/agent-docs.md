# Agent-facing docs (package readme, consumer skill, llms.txt, llms-full.txt)

A coding agent in a project that consumes the packages reads three things without being asked: `readme-nuget.md`, which both packages carry at their root, the XML docs beside each assembly in `~/.nuget/packages/<id>/<version>/lib/<tfm>/`, and, when a developer installs it, the consumer skill `skills/openspecification/SKILL.md`. The docs site adds `docs/llms.txt`, a link map of its pages, and since #176 `docs/llms-full.txt`, a single-file reference inlining `docs/llms.txt`'s non-`Optional` pages in order (omitting `CHANGELOG.md`, moved to `## Optional` in #221; generated and drift-checked by `scripts/generate-llms-full.py` and `tests/llms-full.sh`). Since #137 (updated for v12 in #221) each is written against the current API, and its examples compile against the packed packages.

## Sub-features

- `readme`: each package in `verify pack`'s feed holds `readme-nuget.md` at its root, the same file as the tree's.
- `examples`: every ```csharp block of `readme-nuget.md` and of `skills/openspecification/SKILL.md` compiles in a package consumer, through `agent-docs/docs-example.sh`.
- `pitfall-*`: each "don't" in the skill's pitfalls list and the package readme's "Rules that throw" / "Page" guidance, run as written by `agent-docs/efcore/` (`PitfallDriver.cs` and `PitfallProbes.cs`) on SQL Server, throws the exception named in both docs with 0 SQL commands, and a package consumer's build shows the OSPEC warning (`OSPEC001` to `OSPEC007`) both docs name.
- `rule-ids`: `agent-docs/rule-ids.sh` confirms every `OSPECxxx` ID declared in `src/OpenSpecification.Analyzers/Descriptors.cs` has a non-range rule entry in `readme-nuget.md`, `skills/openspecification/SKILL.md`, `docs/usage/analyzers.md`, and a marked probe in `agent-docs/efcore/PitfallProbes.cs`.
- `xml-docs`: the packed `lib/<tfm>/*.xml` files hold each member's rules, such as which execution paths reject a `PostProcessingAction`.
- `llms-full`: `scripts/generate-llms-full.py --check` confirms `docs/llms-full.txt` matches `docs/llms.txt`'s non-`Optional` pages in order (with source YAML front matter stripped and LF line endings), and `tests/llms-full.sh` exercises generation, drift detection, and non-destructive failure paths in isolated `--root` fixtures.

## How to get to it (user POV)

`dotnet add package OpenSpecification.EntityFrameworkCore`, then open `~/.nuget/packages/openspecification.entityframeworkcore/<version>/readme-nuget.md`, or hover a method in the IDE for its XML docs. To install the skill, copy `skills/openspecification/` into the project's `.claude/skills/` or `.agents/skills/`.

## Driving it with verify

Preconditions:

- `verify doctor` passes, and nuget.org is reachable.
- `T` is a tree from `verify tree <commit>` at #137 or later, `F=$(verify pack "$T")` has made its feed, and `S` is `.agents/skills/verify-specification/agent-docs`.

Recipes:

- **Readme in each package.** For each of `OpenSpecification` and `OpenSpecification.EntityFrameworkCore`, `unzip -p "$F"/<id>.[0-9]*.nupkg readme-nuget.md | diff - "$T"/readme-nuget.md` prints nothing, and `unzip -p "$F"/<id>.[0-9]*.nupkg '*.nuspec' | grep '<readme>'` shows `readme-nuget.md`.

- **Examples compile.** Once per doc and framework:

  ```bash
  C=$(verify efcore-consumer --package --framework net11.0 "$T" "$(basename "$T")-agent-docs-skill")
  "$S"/docs-example.sh "$T" "$C" skills/openspecification/SKILL.md
  verify build "$C" 2>&1
  ```

  Repeat with `readme-nuget.md`, and with `--framework net10.0`. `docs-example.sh` prints how many blocks it copied; `verify build` ends `build: exit 0` with no `error` line and no `OSPEC` warning. A statement block reads `dbContext`, `repository`, `unitOfWork`, `customers`, `filter` and `cancellationToken` from its wrapper method, and `Model.cs` declares `Customer`, `Order`, `CustomerDto` and `AppDbContext`, so an example that uses another undeclared name fails to build, as it would for a reader who copied it.

- **Pitfalls.** A package consumer, so the analyzer runs:

  ```bash
  C=$(verify efcore-consumer --package "$T" "$(basename "$T")-agent-docs-pitfalls")
  verify replace-sources "$C" "$S"/efcore/*.cs
  verify build "$C" 2>&1
  verify run "$C"
  ```

  The build ends `build: exit 0` with one warning each of OSPEC001 to OSPEC008, all in `PitfallProbes.cs`, on the specification or execution call its comment names (and 0 `CS` warnings). OSPEC008 only checks the declaration of `HybridCustomerFilter` and has no runtime exception. The run prints `PASS control-list: 2 rows, 1 sql`, then one `PASS pitfall-<id>: <exception>, 0 sql` per pitfall (including `pitfall-bulk-projection`), then `agent-docs pitfalls: ALL PASS`, and exits 0. Compare each build warning and runtime exception against both `skills/openspecification/SKILL.md`'s pitfalls list and `readme-nuget.md`'s "Rules that throw" / "Page" guidance: the exception and the OSPEC code must match what both docs say.

- **Rule-ID parity.** Run `"$S"/rule-ids.sh --root "$T"`: prints `ok: all <n> analyzer rule IDs (...) covered across 4 agent-docs/analyzer files` and exits 0 (and exits 1 naming the file and ID if any ID from `Descriptors.cs` is omitted outside a range phrase).

- **XML docs.** `unzip -p "$F"/OpenSpecification.[0-9]*.nupkg lib/net11.0/OpenSpecification.xml` and the EF Core package's `lib/net11.0/OpenSpecification.EntityFrameworkCore.xml`; read the `<member name="M:...">` entries of the methods the criterion names.

- **Single-file docs (`llms-full.txt`).** For a tree at #176 or later, run `python3 "$T"/scripts/generate-llms-full.py --check --root "$T"` (prints the up-to-date page/section count and exits 0; regenerating in a copy leaves `docs/llms-full.txt` byte-identical, omitting `Optional` entries such as `CHANGELOG.md`) and `"$T"/tests/llms-full.sh` (exercises manifest ordering, `Optional` omission including GitHub-blob `CHANGELOG.md`, front-matter stripping, CRLF normalization, drift detection, and non-destructive error paths in isolated `--root` fixtures).

## Gotchas

- `docs-example.sh` copies only blocks fenced exactly ```csharp. Fence a "don't" example any other way, or keep it inline, or it compiles into the consumer and its OSPEC warning or error shows there.
- A declaration block becomes a file of its own, so two blocks in one doc that declare the same type name fail with CS0101; give each example its own names.
- Without `--package`, the consumer references the provider's project, which carries no analyzer: the pitfalls build shows no OSPEC warning.
