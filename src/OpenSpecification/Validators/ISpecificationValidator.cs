namespace OpenSpecification;

/// <summary>
/// Validates a single entity against a specification's criteria.
/// </summary>
public interface ISpecificationValidator
{
    /// <summary>
    /// Determines whether <paramref name="entity"/> satisfies the criteria defined by <paramref name="specification"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="entity">The entity to validate.</param>
    /// <param name="specification">The specification whose criteria are checked.</param>
    /// <returns><see langword="true"/> if <paramref name="entity"/> satisfies the specification's criteria; otherwise, <see langword="false"/>.</returns>
    bool IsValid<T>(T entity, ISpecification<T> specification);
}
