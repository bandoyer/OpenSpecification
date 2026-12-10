#if NET10_0
using System.Runtime.ExceptionServices;
#endif
using OpenSpecification.Paging;

namespace OpenSpecification.EntityFrameworkCore;

// Counts, then reads one page when the count is non-zero, for each paged method of this provider. The caller builds
// both queries from the specification, so a repository's ApplySpecification override shapes both and validates the
// specification before any SQL runs.
internal static class PagedQuery
{
    internal static Task<PagedResult<TResult>> ToPagedResultAsync<TCount, TResult>(
      IQueryable<TCount> countQuery,
      IQueryable<TResult> pageQuery,
      IPagingFilter filter,
      PaginationSettings settings,
      CancellationToken cancellationToken)
    {
        return ToPagedResultAsync(countQuery.CountAsync(cancellationToken), pageQuery, filter, settings, cancellationToken);
    }

    // A projection's total counts the rows its pages hold, which is also what CountAsync<TResult> returns.
    internal static Task<PagedResult<TResult>> ToPagedResultAsync<T, TResult>(
      IQueryable<T> criteriaQuery,
      IQueryable<TResult> pageQuery,
      ISpecification<T, TResult> specification,
      IPagingFilter filter,
      PaginationSettings settings,
      CancellationToken cancellationToken)
    {
        return ToPagedResultAsync(
            CountCoreAsync(criteriaQuery, specification, validateOrdering: ResultOrderHelper.HasOwnOrdering(specification), cancellationToken),
            pageQuery, filter, settings, cancellationToken);
    }

    private static async Task<PagedResult<TResult>> ToPagedResultAsync<TResult>(
      Task<int> countTask,
      IQueryable<TResult> pageQuery,
      IPagingFilter filter,
      PaginationSettings settings,
      CancellationToken cancellationToken)
    {
        var count = await countTask.ConfigureAwait(false);
        var pagination = Pagination.Create(count, filter, settings);
        if (pagination.TotalItems == 0)
        {
            return new PagedResult<TResult>([], pagination);
        }

        var items = await pageQuery.ApplyPage(pagination).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new PagedResult<TResult>(items, pagination);
    }

    // Counts the projected rows of a specification from its criteria-only query: one per entity for Select, the
    // flattened rows for SelectMany, surviving groups (or distinct projected group results) for GroupBy, and
    // deduplicated projected rows when Distinct() is enabled. Skip, Take and ordering don't change it.
    internal static Task<int> CountAsync<T, TResult>(
      IQueryable<T> criteriaQuery,
      ISpecification<T, TResult> specification,
      CancellationToken cancellationToken)
        => CountCoreAsync(criteriaQuery, specification, validateOrdering: true, cancellationToken);

    private static Task<int> CountCoreAsync<T, TResult>(
      IQueryable<T> criteriaQuery,
      ISpecification<T, TResult> specification,
      bool validateOrdering,
      CancellationToken cancellationToken)
    {
        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            if (validateOrdering)
            {
                GroupByHelper.Validate(specification, groupByPlan);
            }

            if (DistinctEvaluator.IsDistinctSpecification(specification))
            {
                var projectedGroupQuery = groupByPlan.ApplyGroupProjection(criteriaQuery, specification);
#if NET10_0
                return CountDistinctAsync(projectedGroupQuery, groupByPlan.ResultSelectorExpression, cancellationToken);
#else
                return projectedGroupQuery.Distinct().CountAsync(cancellationToken);
#endif
            }

            return groupByPlan.ApplyCount(criteriaQuery).CountAsync(cancellationToken);
        }

        if (validateOrdering)
        {
            ValidateProjection(specification);
        }
        else
        {
            if (specification.Selector is null && specification.SelectorMany is null) throw SpecificationErrors.SelectorNotFound(specification);
            if (specification.Selector is not null && specification.SelectorMany is not null) throw SpecificationErrors.ConcurrentSelectors(specification);
        }

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
#if NET10_0
            return specification.Selector is not null
                ? CountDistinctAsync(criteriaQuery.Select(specification.Selector), specification.Selector, cancellationToken)
                : CountDistinctAsync(criteriaQuery.SelectMany(specification.SelectorMany!), specification.SelectorMany!, cancellationToken);
#else
            return specification.Selector is not null
                ? criteriaQuery.Select(specification.Selector).Distinct().CountAsync(cancellationToken)
                : criteriaQuery.SelectMany(specification.SelectorMany!).Distinct().CountAsync(cancellationToken);
#endif
        }

        return specification.SelectorMany is null
            ? criteriaQuery.CountAsync(cancellationToken)
            : criteriaQuery.SelectMany(specification.SelectorMany).CountAsync(cancellationToken);
    }

    // Whether CountAsync would be greater than zero, as an EXISTS query. Distinct() doesn't change the answer.
    internal static Task<bool> AnyAsync<T, TResult>(
      IQueryable<T> criteriaQuery,
      ISpecification<T, TResult> specification,
      CancellationToken cancellationToken)
    {
        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            GroupByHelper.Validate(specification, groupByPlan);
            return groupByPlan.ApplyCount(criteriaQuery).AnyAsync(cancellationToken);
        }

        ValidateProjection(specification);

        return specification.SelectorMany is null
            ? criteriaQuery.AnyAsync(cancellationToken)
            : criteriaQuery.SelectMany(specification.SelectorMany).AnyAsync(cancellationToken);
    }

    // The checks SpecificationEvaluator.GetQuery runs on a non-grouped projection, so a count fails as a list would.
    private static void ValidateProjection<T, TResult>(ISpecification<T, TResult> specification)
    {
        if (specification.Selector is null && specification.SelectorMany is null) throw SpecificationErrors.SelectorNotFound(specification);
        if (specification.Selector is not null && specification.SelectorMany is not null) throw SpecificationErrors.ConcurrentSelectors(specification);

        ResultOrderHelper.ValidateNonGroupedProjection(specification);
    }

#if NET10_0
    // EF Core 10 throws InvalidOperationException when translating Distinct().CountAsync() over a projection that
    // instantiates a type through a parameterized constructor (such as a positional record); EF Core 11 fixes this
    // upstream, so this fallback is compiled only on net10.0. Run Distinct().CountAsync() first so unaffected
    // projections stay on the fast path with zero regressions, and fall back to GroupBy(x => x).CountAsync() only
    // on exact InvalidOperationException for parameterized-constructor projections.
    private static async Task<int> CountDistinctAsync<TResult>(
      IQueryable<TResult> projectedQuery,
      Expression? selectorExpression,
      CancellationToken cancellationToken)
    {
        try
        {
            return await projectedQuery.Distinct().CountAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex) when (ex.GetType() == typeof(InvalidOperationException)
            && ContainsParameterizedConstructor(selectorExpression))
        {
            try
            {
                return await projectedQuery.GroupBy(x => x).CountAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                ExceptionDispatchInfo.Capture(ex).Throw();
                throw;
            }
        }
    }

    private static bool ContainsParameterizedConstructor(Expression? expression)
    {
        if (expression is null)
        {
            return false;
        }

        var finder = new ParameterizedConstructorFinder();
        finder.Visit(expression);
        return finder.Found;
    }

    private sealed class ParameterizedConstructorFinder : ExpressionVisitor
    {
        public bool Found { get; private set; }

        public override Expression? Visit(Expression? node)
            => Found ? node : base.Visit(node);

        protected override Expression VisitNew(NewExpression node)
        {
            if (node.Arguments.Count > 0 && node.Members is null)
            {
                Found = true;
                return node;
            }

            return base.VisitNew(node);
        }
    }
#endif
}
