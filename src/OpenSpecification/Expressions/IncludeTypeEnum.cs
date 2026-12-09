namespace OpenSpecification;

/// <summary>
/// Specifies whether an include expression represents a root <c>Include</c> or a chained <c>ThenInclude</c>.
/// </summary>
public enum IncludeTypeEnum
{
    /// <summary>
    /// A root navigation property include.
    /// </summary>
    Include = 1,

    /// <summary>
    /// A chained navigation property include following a previous <see cref="Include"/> or <see cref="ThenInclude"/>.
    /// </summary>
    ThenInclude = 2
}
