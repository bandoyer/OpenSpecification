; Shipped analyzer releases
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

## Release 11.0.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
OSPEC001 | Usage | Warning | Projection specification has no selector
OSPEC002 | Usage | Warning | Conflicting ordering, paging or GroupBy clauses
OSPEC003 | Usage | Warning | Paged query on a specification that sets Skip or Take
OSPEC004 | Usage | Warning | PostProcessingAction on an execution path that doesn't support it
OSPEC005 | Usage | Warning | Duplicate Skip, Take, GroupBy or primary OrderBy
OSPEC006 | Usage | Warning | Multiple selectors in one specification

