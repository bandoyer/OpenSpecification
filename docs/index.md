---
layout: default
title: Overview
nav_order: 1
has_children: false
---
# Overview

The [Specification pattern](https://deviq.com/design-patterns/specification-pattern) encapsulates query logic in its own class, and promotes reuse of common queries. Specifications can be independently unit tested. When combined with the [Repository](https://deviq.com/design-patterns/repository-pattern) pattern, it can also help to keep it from growing with too many additional custom query methods.

## Benefits

The main benefits offered by the specification pattern in general and this package in particular are:

- Keep data access query logic in one place
- Keep data access query logic in the domain layer
- Reuse common queries throughout your application
- Provide good names to common queries to facilitate reuse and elevate language used to describe the app's behavior
- Eliminate common pain points of Repository pattern (hiding ORM data shaping features, requiring many custom query methods)

## Installing OpenSpecification

Install OpenSpecification from NuGet. The latest version is available here:

[https://www.nuget.org/packages/OpenSpecification/](https://www.nuget.org/packages/OpenSpecification/)

Alternately, add it to a project using this CLI command:

```powershell
dotnet add package OpenSpecification
```

## Getting Started

Read the [Getting Started section](getting-started/). You can also [review the sample applications that are available in the GitHub repository](https://github.com/bandoyer/OpenSpecification/tree/main/samples).

## For coding agents

- [llms.txt](llms.txt): a link map of these pages, for an agent to read first.
- [llms-full.txt](llms-full.txt): the full reference inlined into one file (every section of `llms.txt` except `Optional`, in order).
- [The consumer agent skill](https://github.com/bandoyer/OpenSpecification/blob/main/skills/openspecification/SKILL.md): copy `skills/openspecification/` into your project's `.claude/skills/` or `.agents/skills/` folder, so your coding agent writes v12 code rather than remembered Ardalis.Specification APIs.
- The packages carry a quick reference (`readme-nuget.md`) and XML docs that state each method's rules, and the build reports OSPEC001-OSPEC006 [analyzer warnings](usage/analyzers.md).

## Docs theme notes

This docs site is using the [Just the Docs theme](https://just-the-docs.github.io/just-the-docs/). Details on how to configure its metadata and navigation can be found [here](https://just-the-docs.github.io/just-the-docs/docs/navigation-structure/).
