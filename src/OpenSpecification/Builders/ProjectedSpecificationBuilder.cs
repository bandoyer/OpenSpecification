namespace OpenSpecification;

/// <summary>
/// Represents a specification builder in the post-projection stage after <c>Select</c> or <c>SelectMany</c>.
/// </summary>
/// <typeparam name="T">The type of the entity.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public interface IProjectedSpecificationBuilder<T, TResult>
{
    /// <summary>
    /// Gets the specification associated with this builder.
    /// </summary>
    Specification<T, TResult> Specification { get; }
}

/// <summary>
/// Represents an ordered projected specification builder after post-projection <c>OrderBy</c> or <c>OrderByDescending</c>.
/// </summary>
/// <typeparam name="T">The type of the entity.</typeparam>
/// <typeparam name="TResult">The type of the projected result.</typeparam>
public interface IOrderedProjectedSpecificationBuilder<T, TResult>
    : IProjectedSpecificationBuilder<T, TResult>
{
}

internal class ProjectedSpecificationBuilder<T, TResult>
    : IProjectedSpecificationBuilder<T, TResult>
{
    public Specification<T, TResult> Specification { get; }

    public ProjectedSpecificationBuilder(Specification<T, TResult> specification)
    {
        Specification = specification;
    }
}

internal sealed class OrderedProjectedSpecificationBuilder<T, TResult>
    : ProjectedSpecificationBuilder<T, TResult>, IOrderedProjectedSpecificationBuilder<T, TResult>
{
    internal bool IsChainDiscarded { get; }

    public OrderedProjectedSpecificationBuilder(Specification<T, TResult> specification, bool isChainDiscarded = false)
        : base(specification)
    {
        IsChainDiscarded = isChainDiscarded;
    }
}
