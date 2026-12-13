using Microsoft.EntityFrameworkCore.Query;

namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// Applies strongly typed <see cref="ISpecification{T}.IncludeExpressions"/> to an EF Core query without reflection or runtime expression compilation.
/// </summary>
public class IncludeEvaluator : IEvaluator
{
    private IncludeEvaluator() { }

    /// <summary>
    /// Gets the singleton instance of <see cref="IncludeEvaluator"/>.
    /// </summary>
    public static IncludeEvaluator Instance { get; } = new();

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class
    {
        if (specification is Specification<T> builtIn)
        {
            var ownIncludes = builtIn.OneOrManyIncludeExpressions;
            if (ownIncludes.IsEmpty) return query;

            var specBuilder = EfCoreIncludeQueryBuilder<T>.Instance;
            if (ownIncludes.SingleOrDefault is { } single)
            {
                return ApplyStep(query, single, specBuilder, specification);
            }

            foreach (var includeExpression in ownIncludes.List)
            {
                query = ApplyStep(query, includeExpression, specBuilder, specification);
            }

            return query;
        }

        var fallbackIncludes = specification.IncludeExpressions;
        if (fallbackIncludes is null) return query;

        var builder = EfCoreIncludeQueryBuilder<T>.Instance;
        foreach (var includeExpression in fallbackIncludes)
        {
            query = ApplyStep(query, includeExpression, builder, specification);
        }

        return query;
    }

    private static IQueryable<T> ApplyStep<T>(
        IQueryable<T> query,
        IncludeExpressionInfo<T> includeExpression,
        EfCoreIncludeQueryBuilder<T> builder,
        ISpecification<T> specification) where T : class
    {
        try
        {
            return includeExpression.Apply(query, builder);
        }
        catch (IncludeChainMismatchException ex)
        {
            var expectedType = SpecificationErrors.FormatTypeName(ex.ExpectedPreviousProperty);
            var message = ex.AfterEnumerable
                ? $"Specification '{SpecificationErrors.TypeName(specification)}' has a malformed ThenIncludeAfterEnumerable step expecting a preceding collection Include yielding 'IEnumerable<{expectedType}>'. Ensure a matching collection Include(...) precedes ThenIncludeAfterEnumerable(...), and use ThenInclude(...) after reference navigations."
                : $"Specification '{SpecificationErrors.TypeName(specification)}' has a malformed ThenInclude step expecting a preceding Include yielding '{expectedType}'. Ensure a matching Include(...) precedes ThenInclude(...), and use ThenIncludeAfterEnumerable(...) after collection navigations.";
            throw new InvalidCastException(message);
        }
    }

    private sealed class IncludeChainMismatchException(Type expectedPreviousProperty, bool afterEnumerable) : Exception
    {
        public Type ExpectedPreviousProperty { get; } = expectedPreviousProperty;
        public bool AfterEnumerable { get; } = afterEnumerable;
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
        {
            if (query is IIncludableQueryable<T, TPreviousProperty> includable)
            {
                return EntityFrameworkQueryableExtensions.ThenInclude(includable, navigationSelector);
            }

            throw new IncludeChainMismatchException(typeof(TPreviousProperty), afterEnumerable: false);
        }

        public IQueryable<T> ThenIncludeAfterEnumerable<TPreviousProperty, TProperty>(
            IQueryable<T> query,
            Expression<Func<TPreviousProperty, TProperty>> navigationSelector)
        {
            if (query is IIncludableQueryable<T, IEnumerable<TPreviousProperty>> includable)
            {
                return EntityFrameworkQueryableExtensions.ThenInclude(includable, navigationSelector);
            }

            throw new IncludeChainMismatchException(typeof(TPreviousProperty), afterEnumerable: true);
        }
    }
}
