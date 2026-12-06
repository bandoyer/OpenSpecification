namespace OpenSpecification;

/// <summary>
/// Represents a specification that can ignore specific named query filters.
/// </summary>
public interface IIgnoredQueryFiltersSpecification
{
    /// <summary>
    /// The collection of named query filter keys to ignore.
    /// </summary>
    IEnumerable<string> IgnoredQueryFilters { get; }
}
