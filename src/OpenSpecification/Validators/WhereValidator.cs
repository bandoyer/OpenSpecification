namespace OpenSpecification;

public class WhereValidator : IValidator
{
    private WhereValidator() { }
    public static WhereValidator Instance { get; } = new WhereValidator();

    public bool IsValid<T>(T entity, ISpecification<T> specification)
    {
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

        foreach (var whereExpr in fallbackWhere!)
        {
            if (whereExpr.FilterFunc(entity) == false) return false;
        }
        return true;
    }
}
