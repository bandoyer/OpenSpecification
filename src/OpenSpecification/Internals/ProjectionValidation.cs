namespace OpenSpecification;

internal static class ProjectionValidation
{
    internal static IGroupByPlan<T, TResult>? Validate<T, TResult>(ISpecification<T, TResult> specification)
    {
        if (GroupByHelper.GetPlan(specification) is { } plan)
        {
            ValidateGrouped(specification, plan);
            return plan;
        }

        ValidateNonGrouped(specification);
        return null;
    }

    internal static void ValidateGrouped<T, TResult>(ISpecification<T, TResult> specification, IGroupByPlan<T, TResult> plan)
    {
        if (specification.GetSelector() is not null || specification.GetSelectorMany() is not null)
            throw SpecificationErrors.ConcurrentSelectors(specification);

        if (!plan.HasResultSelector)
            throw SpecificationErrors.SelectorNotFound(specification);

        if (ResultOrderHelper.HasEntityOrdering(specification))
            throw SpecificationErrors.NotSupported(specification, "orders entities before GroupBy", "Remove entity OrderBy from the specification.");

        if (ResultOrderHelper.HasEntityPaging(specification))
            throw SpecificationErrors.NotSupported(specification, "applies entity Skip or Take before GroupBy", "Remove entity Skip and Take from the specification.");

        if (ResultOrderHelper.HasResultPaging(specification))
            throw SpecificationErrors.NotSupported(specification, "applies post-projection ResultSkip or ResultTake on a GroupBy specification", "Use group-stage Skip or Take on GroupBy(...).Select(...) instead.");

        if (DistinctEvaluator.IsDistinctSpecification(specification) && plan.HasOrdering)
            throw SpecificationErrors.NotSupported(specification, "orders groups before a distinct grouped projection", "Remove group OrderBy from the specification.");

        if (plan.HasOrdering && ResultOrderHelper.HasOrdering(specification))
            throw SpecificationErrors.NotSupported(specification, "combines group OrderBy with post-select OrderBy", "Remove either group OrderBy or post-select OrderBy from the specification.");
    }

    internal static void ValidateNonGrouped<T, TResult>(ISpecification<T, TResult> specification)
    {
        ValidateSelectors(specification);

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            if (ResultOrderHelper.HasEntityOrdering(specification))
                throw SpecificationErrors.NotSupported(specification, "orders entities before a distinct projection", "Remove OrderBy from the specification.");

            if (ResultOrderHelper.HasEntityPaging(specification))
                throw SpecificationErrors.NotSupported(specification, "applies entity Skip or Take before a distinct projection", "Move Skip and Take after Select(...).Distinct() or SelectMany(...).Distinct().");
        }
        else if (ResultOrderHelper.HasEntityPaging(specification))
        {
            if (ResultOrderHelper.HasOrdering(specification))
                throw SpecificationErrors.NotSupported(specification, "applies entity Skip or Take before post-projection OrderBy", "Move Skip and Take after Select(...).OrderBy(...) or SelectMany(...).OrderBy(...).");

            if (ResultOrderHelper.HasResultPaging(specification))
                throw SpecificationErrors.NotSupported(specification, "combines entity Skip or Take with post-projection Skip or Take", "Use either entity Skip/Take before Select/SelectMany or post-projection Skip/Take after it, not both.");
        }
        else if (ResultOrderHelper.HasOrdering(specification) && ResultOrderHelper.HasEntityOrdering(specification))
        {
            throw SpecificationErrors.NotSupported(specification, "combines entity OrderBy with post-projection OrderBy", "Remove either entity OrderBy or post-projection OrderBy from the specification.");
        }
    }

    private static void ValidateSelectors<T, TResult>(ISpecification<T, TResult> specification)
    {
        var hasSelector = specification.GetSelector() is not null;
        var hasMany = specification.GetSelectorMany() is not null;
        if (!hasSelector && !hasMany) throw SpecificationErrors.SelectorNotFound(specification);
        if (hasSelector && hasMany) throw SpecificationErrors.ConcurrentSelectors(specification);
    }
}
