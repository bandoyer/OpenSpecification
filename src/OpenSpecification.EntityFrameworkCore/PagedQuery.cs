using System.Runtime.ExceptionServices;
using OpenSpecification.Paging;

namespace OpenSpecification.EntityFrameworkCore;

// Counts, then reads one page, for each paged method of this provider. The caller builds both queries from the
// specification, so a repository's ApplySpecification override shapes both.
internal static class PagedQuery
{
    internal static async Task<PagedResult<TResult>> ToPagedResultAsync<TCount, TResult>(
      IQueryable<TCount> countQuery,
      IQueryable<TResult> pageQuery,
      IPagingFilter filter,
      PaginationSettings settings,
      CancellationToken cancellationToken)
    {
        var count = await countQuery.CountAsync(cancellationToken);
        var pagination = Pagination.Create(count, filter, settings);
        var items = await pageQuery.ApplyPage(pagination).ToListAsync(cancellationToken);

        return new PagedResult<TResult>(items, pagination);
    }

    // A projection's total counts the rows its pages hold: one per entity for Select, the flattened rows for
    // SelectMany, surviving groups (or distinct projected group results) for GroupBy, and deduplicated projected rows
    // when Distinct() is enabled.
    internal static Task<PagedResult<TResult>> ToPagedResultAsync<T, TResult>(
      IQueryable<T> criteriaQuery,
      IQueryable<TResult> pageQuery,
      ISpecification<T, TResult> specification,
      IPagingFilter filter,
      PaginationSettings settings,
      CancellationToken cancellationToken)
    {
        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            return DistinctEvaluator.IsDistinctSpecification(specification)
                ? ToDistinctPagedResultAsync(
                    groupByPlan.ApplyGroupProjection(criteriaQuery),
                    groupByPlan.ResultSelectorExpression,
                    pageQuery,
                    filter,
                    settings,
                    cancellationToken)
                : ToPagedResultAsync(groupByPlan.ApplyCount(criteriaQuery), pageQuery, filter, settings, cancellationToken);
        }

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            return specification.Selector is not null
                ? ToDistinctPagedResultAsync(
                    criteriaQuery.Select(specification.Selector),
                    specification.Selector,
                    pageQuery,
                    filter,
                    settings,
                    cancellationToken)
                : ToDistinctPagedResultAsync(
                    criteriaQuery.SelectMany(specification.SelectorMany!),
                    specification.SelectorMany!,
                    pageQuery,
                    filter,
                    settings,
                    cancellationToken);
        }

        return specification.SelectorMany is null
            ? ToPagedResultAsync(criteriaQuery, pageQuery, filter, settings, cancellationToken)
            : ToPagedResultAsync(criteriaQuery.SelectMany(specification.SelectorMany), pageQuery, filter, settings, cancellationToken);
    }

    private static async Task<PagedResult<TResult>> ToDistinctPagedResultAsync<TResult>(
      IQueryable<TResult> projectedQuery,
      Expression? selectorExpression,
      IQueryable<TResult> pageQuery,
      IPagingFilter filter,
      PaginationSettings settings,
      CancellationToken cancellationToken)
    {
        var count = await CountDistinctAsync(projectedQuery, selectorExpression, cancellationToken);
        var pagination = Pagination.Create(count, filter, settings);
        var items = await pageQuery.ApplyPage(pagination).ToListAsync(cancellationToken);

        return new PagedResult<TResult>(items, pagination);
    }

    // EF Core 8-10 throws InvalidOperationException when translating Distinct().CountAsync() over a projection that
    // instantiates a type through a parameterized constructor (such as a positional record); EF Core 11 fixes this
    // upstream. Run Distinct().CountAsync() first so unaffected projections and EF Core 11+ stay on the fast path
    // with zero regressions, and fall back to GroupBy(x => x).CountAsync() only on exact InvalidOperationException
    // for parameterized-constructor projections.
    private static async Task<int> CountDistinctAsync<TResult>(
      IQueryable<TResult> projectedQuery,
      Expression? selectorExpression,
      CancellationToken cancellationToken)
    {
        try
        {
            return await projectedQuery.Distinct().CountAsync(cancellationToken);
        }
        catch (InvalidOperationException ex) when (ex.GetType() == typeof(InvalidOperationException)
            && ContainsParameterizedConstructor(selectorExpression))
        {
            try
            {
                return await projectedQuery.GroupBy(x => x).CountAsync(cancellationToken);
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
}
