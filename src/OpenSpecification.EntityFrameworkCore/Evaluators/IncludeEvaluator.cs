using Microsoft.EntityFrameworkCore.Query;

namespace OpenSpecification.EntityFrameworkCore;

public class IncludeEvaluator : IEvaluator
{
    private IncludeEvaluator() { }
    public static IncludeEvaluator Instance = new();

    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> spec)
        {
            if (spec.OneOrManyIncludeExpressions.IsEmpty) return query;

            var specBuilder = EfCoreIncludeQueryBuilder<T>.Instance;
            if (spec.OneOrManyIncludeExpressions.SingleOrDefault is { } single)
            {
                return single.Apply(query, specBuilder);
            }

            foreach (var includeExpression in spec.OneOrManyIncludeExpressions.List)
            {
                query = includeExpression.Apply(query, specBuilder);
            }

            return query;
        }

        var builder = EfCoreIncludeQueryBuilder<T>.Instance;
        foreach (var includeExpression in specification.IncludeExpressions)
        {
            query = includeExpression.Apply(query, builder);
        }

        return query;
    }

    private sealed class EfCoreIncludeQueryBuilder<T> : IIncludeQueryBuilder<T> where T : class
    {
        public static readonly EfCoreIncludeQueryBuilder<T> Instance = new();

        public IQueryable<T> Include<TProperty>(
            IQueryable<T> query,
            Expression<Func<T, TProperty>> navigationSelector)
            => EntityFrameworkQueryableExtensions.Include(query, navigationSelector);

        public IQueryable<T> ThenInclude<TPreviousProperty, TProperty>(
            IQueryable<T> query,
            Expression<Func<TPreviousProperty, TProperty>> navigationSelector)
            => EntityFrameworkQueryableExtensions.ThenInclude(
                (IIncludableQueryable<T, TPreviousProperty>)query,
                navigationSelector);

        public IQueryable<T> ThenIncludeAfterEnumerable<TPreviousProperty, TProperty>(
            IQueryable<T> query,
            Expression<Func<TPreviousProperty, TProperty>> navigationSelector)
            => EntityFrameworkQueryableExtensions.ThenInclude(
                (IIncludableQueryable<T, IEnumerable<TPreviousProperty>>)query,
                navigationSelector);
    }
}
