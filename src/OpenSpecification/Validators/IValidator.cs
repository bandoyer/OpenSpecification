namespace OpenSpecification;

/// <summary>
/// Validates a single entity against a specific subset of a specification's criteria (for example, <c>Where</c> or <c>Search</c>).
/// </summary>
public interface IValidator
{
    /// <summary>
    /// Determines whether <paramref name="entity"/> satisfies this validator's criteria from <paramref name="specification"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="entity">The entity to validate.</param>
    /// <param name="specification">The specification whose criteria are checked.</param>
    /// <returns><see langword="true"/> if <paramref name="entity"/> satisfies the criteria; otherwise, <see langword="false"/>.</returns>
    bool IsValid<T>(T entity, ISpecification<T> specification);
}
