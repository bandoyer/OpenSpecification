using Microsoft.CodeAnalysis;

namespace OpenSpecification.Analyzers;

// Each help link points to the rule's section in docs/usage/analyzers.md.
internal static class Descriptors
{
    private const string Category = "Usage";
    private const string HelpBase = "https://github.com/bandoyer/OpenSpecification/blob/main/docs/usage/analyzers.md#";

    public static readonly DiagnosticDescriptor MissingSelector = Create(
        "OSPEC001",
        "Projection specification has no selector",
        "Specification '{0}' projects to '{1}' but never calls Select, SelectMany or GroupBy(...).Select(...), so evaluating it throws SelectorNotFoundException. Add Query.Select(...), Query.SelectMany(...) or Query.GroupBy(...).Select(...).",
        "A Specification<T, TResult> needs a Select, SelectMany or grouped Select call (GroupBy(...).Select(...) or GroupBy(key, result)); without one, every query that evaluates it throws SelectorNotFoundException.");

    public static readonly DiagnosticDescriptor EntityOrderWithProjectionOrder = Create(
        "OSPEC002",
        "Conflicting ordering, paging or GroupBy clauses",
        "Specification '{0}' {1}, so evaluating it throws NotSupportedException. {2}",
        "A projection specification can't combine entity OrderBy or entity Skip/Take with Distinct() or post-projection OrderBy, combine entity Skip/Take with post-projection Skip/Take, combine entity OrderBy, Skip or Take with GroupBy, or combine group OrderBy with Distinct() or post-select OrderBy; evaluating it throws NotSupportedException.");

    public static readonly DiagnosticDescriptor PagedWithSkipTake = Create(
        "OSPEC003",
        "Paged query on a specification that sets Skip or Take",
        "Specification '{0}' sets {1}, so {2} throws ArgumentException. Remove Skip and Take from the specification and pass an IPagingFilter to {2}.",
        "PagedListAsync, ToPagedListAsync and EvaluatePaged take the page from the IPagingFilter and reject a positive Skip or any Take, including group and result paging.");

    public static readonly DiagnosticDescriptor PostProcessingNotSupported = Create(
        "OSPEC004",
        "PostProcessingAction on an execution path that doesn't support it",
        "Specification '{0}' defines {1}, which {2} doesn't support, so it throws NotSupportedException. {3}",
        "Only ListAsync, ToListAsync, ToEnumerableAsync and Evaluate apply a PostProcessingAction; every other execution path, the projection list paths for an entity-level PostProcessingAction, and grouped Evaluate for an entity-level PostProcessingAction throw NotSupportedException.");

    public static readonly DiagnosticDescriptor DuplicateCall = Create(
        "OSPEC005",
        "Duplicate Skip, Take, GroupBy or primary OrderBy",
        "Specification '{0}' calls {1} a second time, so it throws {2}. {3}",
        "A specification takes one Skip, one Take, one GroupBy and one primary OrderBy chain; a second unconditional call throws a Duplicate*Exception.");

    public static readonly DiagnosticDescriptor ConcurrentSelectors = Create(
        "OSPEC006",
        "Multiple selectors in one specification",
        "Specification '{0}' calls both {1} and {2}, so evaluating it throws ConcurrentSelectorsException. Keep one selector.",
        "A projection specification takes one selector: Select, SelectMany, or GroupBy; combining any two throws ConcurrentSelectorsException.");

    public static readonly DiagnosticDescriptor BulkProjectionNotSupported = Create(
        "OSPEC007",
        "Projection specification passed to a bulk operation",
        "Specification '{0}' is a projection specification (ISpecification<T, TResult>), which {1} doesn't support, so it throws NotSupportedException. Use an entity specification (ISpecification<T>) instead.",
        "DeleteRangeAsync(ISpecification<T>), ExecuteDeleteAsync and ExecuteUpdateAsync operate on entities and throw NotSupportedException for a projection specification (ISpecification<T, TResult>).");

    public static readonly DiagnosticDescriptor HybridSpecification = Create(
        "OSPEC008",
        "Migrate a hybrid specification",
        "Hybrid specification '{0}' supplies '{1}' outside the builder. Configure the query through Query or implement the specification interface directly without deriving from Specification.",
        "Hybrid specifications combine builder state with reimplemented properties or additional projection interfaces. Built-in evaluators read collection clauses from the builder. Migrate to preserve the intended query.");

    private static DiagnosticDescriptor Create(string id, string title, string message, string description)
        => new(id, title, message, Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, description, HelpBase + id.ToLowerInvariant());
}
