namespace OpenSpecification;

/// <summary>
/// Validates an entity against a specification's <see cref="ISpecification{T}.WhereExpressions"/>.
/// </summary>
public class WhereValidator : IValidator
{
    private WhereValidator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="WhereValidator"/>.
    /// </summary>
    public static WhereValidator Instance { get; } = new WhereValidator();

    /// <inheritdoc/>
    public bool IsValid<T>(T entity, ISpecification<T> specification)
    {
        ArgumentNullException.ThrowIfNull(specification);

        if (Specification<T>.TryGetOwnWhereExpressions(specification, out var ownWhere, out var fallbackWhere))
        {
            if (ownWhere.IsEmpty) return true;
            if (ownWhere.SingleOrDefault is { } whereExpression)
            {
                return whereExpression.FilterFunc(entity);
            }

            foreach (var whereExpr in ownWhere.List)
            {
                if (whereExpr.FilterFunc(entity) == false) return false;
            }
            return true;
        }

        if (fallbackWhere is null) return true;

        foreach (var whereExpr in fallbackWhere)
        {
            if (whereExpr.FilterFunc(entity) == false) return false;
        }
        return true;
    }
}
