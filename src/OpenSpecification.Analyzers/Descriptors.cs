using Microsoft.CodeAnalysis;

namespace OpenSpecification.Analyzers;

// The rules, one per runtime failure a specification can carry from build to first query. docs/usage/analyzers.md
// documents each one; the help link points at its section there.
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
        "Entity OrderBy combined with Distinct or post-projection ordering",
        "Specification '{0}' orders entities with {1} and also {2}, so evaluating it throws NotSupportedException. Order after the projection with Query.Select(...).OrderBy(...), or remove the entity {1}.",
        "A non-grouped projection specification can't order entities when it also calls Distinct() or orders the projected results; evaluating it throws NotSupportedException.");

    public static readonly DiagnosticDescriptor PagedWithSkipTake = Create(
        "OSPEC003",
        "Paged query on a specification that sets Skip or Take",
        "Specification '{0}' sets {1}, so {2} throws ArgumentException. Remove Skip and Take from the specification and pass an IPagingFilter to {2}.",
        "PagedListAsync, ToPagedListAsync and EvaluatePaged take the page from the IPagingFilter and throw ArgumentException for a specification that sets Skip or Take, including a group Skip or Take.");

    public static readonly DiagnosticDescriptor PostProcessingNotSupported = Create(
        "OSPEC004",
        "PostProcessingAction on an execution path that doesn't support it",
        "Specification '{0}' defines {1}, which {2} doesn't support, so it throws NotSupportedException. Remove the PostProcessingAction, or use ListAsync, ToListAsync, ToEnumerableAsync or Evaluate.",
        "Only ListAsync, ToListAsync, ToEnumerableAsync and Evaluate apply a PostProcessingAction; every other execution path, and the projection list paths for an entity-level PostProcessingAction, throws NotSupportedException.");

    public static readonly DiagnosticDescriptor DuplicateCall = Create(
        "OSPEC005",
        "Duplicate Skip, Take, GroupBy or primary OrderBy",
        "Specification '{0}' calls {1} a second time, so it throws {2}. {3}",
        "A specification takes one Skip, one Take, one GroupBy and one primary OrderBy chain; a second unconditional call throws a Duplicate*Exception.");

    public static readonly DiagnosticDescriptor ConcurrentSelectors = Create(
        "OSPEC006",
        "Select and SelectMany in one specification",
        "Specification '{0}' calls both Select and SelectMany, so evaluating it throws ConcurrentSelectorsException. Keep one selector.",
        "A projection specification takes either a Select or a SelectMany selector; with both, evaluating it throws ConcurrentSelectorsException.");

    private static DiagnosticDescriptor Create(string id, string title, string message, string description)
        => new(id, title, message, Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, description, HelpBase + id.ToLowerInvariant());
}
