using System.Data.Entity;
using OpenSpecification.Paging;

namespace OpenSpecification.EntityFramework6;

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

    // A projection's total counts the rows its pages hold: one per entity for Select, flattened rows for ordered
    // SelectMany, distinct projected rows for ordered Distinct projections, and surviving groups (or distinct projected
    // group results) for ordered GroupBy. EF6 refuses Skip on rows that aren't ordered, so unordered SelectMany,
    // unordered Distinct projections, unordered GroupBy specs, and unordered Distinct GroupBy specs fail fast before
    // any query, on every page, rather than serving page 1 and failing on page 2.
    internal static Task<PagedResult<TResult>> ToPagedResultAsync<T, TResult>(
      IQueryable<T> criteriaQuery,
      IQueryable<TResult> pageQuery,
      ISpecification<T, TResult> specification,
      IPagingFilter filter,
      PaginationSettings settings,
      CancellationToken cancellationToken)
    {
        var hasResultOrdering = ResultOrderHelper.HasOrdering(specification);

        if (GroupByHelper.GetPlan(specification) is { } groupByPlan)
        {
            if (DistinctEvaluator.IsDistinctSpecification(specification))
            {
                if (!hasResultOrdering)
                    throw new NotSupportedException("EF6 can't page an unordered Distinct grouped specification, since it can't Skip distinct projected group rows without ordering them. Add a post-select OrderBy to the specification, or evaluate it without paging.");

                return ToPagedResultAsync(groupByPlan.ApplyDistinctCount(criteriaQuery), pageQuery, filter, settings, cancellationToken);
            }

            if (!groupByPlan.HasOrdering && !hasResultOrdering)
                throw new NotSupportedException("EF6 can't page an unordered grouped specification, since it requires OrderBy before Skip. Add a group or post-select OrderBy to the specification, or evaluate it without paging.");

            return ToPagedResultAsync(groupByPlan.ApplyCount(criteriaQuery), pageQuery, filter, settings, cancellationToken);
        }

        if (specification.SelectorMany is not null)
        {
            if (!hasResultOrdering)
                throw new NotSupportedException("EF6 can't page an unordered SelectMany specification, since it can't Skip flattened rows without ordering them. Add OrderByResult to the specification, use a Select specification, or page the entities.");

            var countQuery = DistinctEvaluator.IsDistinctSpecification(specification)
                ? criteriaQuery.SelectMany(specification.SelectorMany).Distinct()
                : criteriaQuery.SelectMany(specification.SelectorMany);

            return ToPagedResultAsync(countQuery, pageQuery, filter, settings, cancellationToken);
        }

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            if (!hasResultOrdering)
                throw new NotSupportedException("EF6 can't page an unordered Distinct projection specification, since it can't Skip distinct projected rows without ordering them. Add OrderByResult to the specification, page the entities, or evaluate it without paging.");

            return ToPagedResultAsync(criteriaQuery.Select(specification.Selector!).Distinct(), pageQuery, filter, settings, cancellationToken);
        }

        return ToPagedResultAsync(criteriaQuery, pageQuery, filter, settings, cancellationToken);
    }
}
