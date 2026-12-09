namespace OpenSpecification;

/// <summary>
/// Whether to (subsequently) sort ascending or descending.
/// </summary>
public enum OrderTypeEnum
{
    /// <summary>
    /// Primary ascending sort order.
    /// </summary>
    OrderBy = 1,

    /// <summary>
    /// Primary descending sort order.
    /// </summary>
    OrderByDescending = 2,

    /// <summary>
    /// Subsequent ascending sort order.
    /// </summary>
    ThenBy = 3,

    /// <summary>
    /// Subsequent descending sort order.
    /// </summary>
    ThenByDescending = 4
}
