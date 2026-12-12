namespace OpenSpecification.Paging;

// What every provider's paged query shares: the checks it makes before it sends a query, and the page it applies.
internal static class PagingExtensions
{
    internal static void EnsurePageable<T>(this ISpecification<T> specification, IPagingFilter filter, PaginationSettings settings, string operationName = "PagedListAsync")
    {
        _ = specification ?? throw new ArgumentNullException(nameof(specification));
        _ = filter ?? throw new ArgumentNullException(nameof(filter));
        _ = settings ?? throw new ArgumentNullException(nameof(settings));

        PostProcessingGuard.EnsureNotSet(specification, operationName);

        // The values PaginationEvaluator applies.
        if (specification.GetSkip() > 0 || specification.GetTake() >= 0)
            throw SpecificationErrors.PagedWithSkipOrTake(specification);
    }

    internal static void EnsurePageable<T, TResult>(this ISpecification<T, TResult> specification, IPagingFilter filter, PaginationSettings settings, string operationName = "PagedListAsync")
    {
        _ = specification ?? throw new ArgumentNullException(nameof(specification));
        _ = filter ?? throw new ArgumentNullException(nameof(filter));
        _ = settings ?? throw new ArgumentNullException(nameof(settings));

        PostProcessingGuard.EnsureNotSet(specification, operationName);

        if (GroupByHelper.GetPlan(specification) is { } plan)
        {
            var hasResultPaging = ResultOrderHelper.HasResultPaging(specification);
            var willThrowGroupPaging = plan.Skip > 0 || plan.Take >= 0;
            if (willThrowGroupPaging || hasResultPaging || specification.GetSkip() >= 0 || specification.GetTake() >= 0 || ResultOrderHelper.HasOwnOrdering(specification))
            {
                GroupByHelper.Validate(specification, plan);
            }

            if (willThrowGroupPaging)
                throw SpecificationErrors.PagedWithSkipOrTake(specification);

            return;
        }

        specification.ValidateSelectors();

        var willThrowPaging = specification.GetSkip() > 0 || specification.GetTake() >= 0 || specification.GetResultSkip() > 0 || specification.GetResultTake() >= 0;
        if (willThrowPaging || (specification.GetSkip() == 0 && ResultOrderHelper.HasOwnOrdering(specification)))
        {
            ResultOrderHelper.ValidateNonGroupedProjection(specification);
        }

        if (willThrowPaging)
            throw SpecificationErrors.PagedWithSkipOrTake(specification);
    }

    internal static IQueryable<T> ApplyPage<T>(this IQueryable<T> query, Pagination pagination)
    {
        // If skip is 0, avoid adding to the IQueryable, as PaginationEvaluator does.
        if (pagination.Skip > 0)
        {
            query = query.Skip(pagination.Skip);
        }

        return query.Take(pagination.PageSize);
    }
}
