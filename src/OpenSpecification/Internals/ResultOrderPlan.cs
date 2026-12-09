namespace OpenSpecification;

internal static class ResultOrderHelper
{
    internal static bool HasOrdering<TResult>(OneOrMany<OrderExpressionInfo<TResult>> steps)
        => !steps.IsEmpty;

    internal static bool HasOrdering<T, TResult>(ISpecification<T, TResult> specification)
        => Specification<T, TResult>.TryGetOwnResultOrderExpressions(specification, out var own, out var fallback)
            ? !own.IsEmpty
            : fallback!.Any();

    // The post-projection ordering comes from ISpecification<T, TResult>.ResultOrderExpressions, read once. A
    // Specification<T, TResult> that doesn't re-implement it returns its own steps without copying them.
    internal static OneOrMany<OrderExpressionInfo<TResult>> GetSteps<T, TResult>(ISpecification<T, TResult> specification)
    {
        if (Specification<T, TResult>.TryGetOwnResultOrderExpressions(specification, out var own, out var fallback))
        {
            return own;
        }

        var steps = new OneOrMany<OrderExpressionInfo<TResult>>();
        foreach (var step in fallback!)
        {
            steps.Add(step);
        }

        return steps;
    }

    internal static bool HasEntityOrdering<T>(ISpecification<T> specification)
        => Specification<T>.TryGetOwnOrderExpressions(specification, out var own, out var fallback)
            ? !own.IsEmpty
            : fallback!.Any();

    // True when both entity and post-projection ordering come from Specification<T, TResult>'s own OneOrMany
    // storage (never a custom or explicitly re-implemented sequence), so re-validating them is O(1) and idempotent.
    internal static bool HasOwnOrdering<T, TResult>(ISpecification<T, TResult> specification)
        => specification is Specification<T, TResult> spec
            && (spec.IsExactBuiltInType
                || (ReferenceEquals(((ISpecification<T>)spec).OrderExpressions, spec.OrderExpressions)
                    && ReferenceEquals(((ISpecification<T, TResult>)spec).ResultOrderExpressions, spec.ResultOrderExpressions)));

    internal static bool HasEntityPaging<T>(ISpecification<T> specification)
        => specification.Skip >= 0 || specification.Take >= 0;

    internal static bool HasResultPaging<T, TResult>(ISpecification<T, TResult> specification)
        => specification.ResultSkip >= 0 || specification.ResultTake >= 0;

    internal static void ValidateNonGroupedProjection<T, TResult>(ISpecification<T, TResult> specification, bool hasResultOrdering)
    {
        var isDistinct = DistinctEvaluator.IsDistinctSpecification(specification);

        if ((isDistinct || hasResultOrdering) && HasEntityOrdering(specification))
        {
            if (isDistinct)
            {
                throw SpecificationErrors.NotSupported(specification, "orders entities before a distinct projection", "Remove OrderBy from the specification.");
            }

            throw SpecificationErrors.NotSupported(specification, "combines entity OrderBy with post-projection OrderBy", "Remove either entity OrderBy or post-projection OrderBy from the specification.");
        }

        if (HasEntityPaging(specification))
        {
            if (isDistinct)
            {
                throw SpecificationErrors.NotSupported(specification, "applies entity Skip or Take before a distinct projection", "Move Skip and Take after Select(...).Distinct() or SelectMany(...).Distinct().");
            }

            if (hasResultOrdering)
            {
                throw SpecificationErrors.NotSupported(specification, "applies entity Skip or Take before post-projection OrderBy", "Move Skip and Take after Select(...).OrderBy(...) or SelectMany(...).OrderBy(...).");
            }

            if (HasResultPaging(specification))
            {
                throw SpecificationErrors.NotSupported(specification, "combines entity Skip or Take with post-projection Skip or Take", "Use either entity Skip/Take before Select/SelectMany or post-projection Skip/Take after it, not both.");
            }
        }
    }

    internal static void ValidateNonGroupedProjection<T, TResult>(ISpecification<T, TResult> specification)
    {
        var isDistinct = DistinctEvaluator.IsDistinctSpecification(specification);
        var hasEntityPaging = HasEntityPaging(specification);

        if (isDistinct)
        {
            if (HasEntityOrdering(specification))
            {
                throw SpecificationErrors.NotSupported(specification, "orders entities before a distinct projection", "Remove OrderBy from the specification.");
            }

            if (hasEntityPaging)
            {
                throw SpecificationErrors.NotSupported(specification, "applies entity Skip or Take before a distinct projection", "Move Skip and Take after Select(...).Distinct() or SelectMany(...).Distinct().");
            }
        }

        if (hasEntityPaging)
        {
            if (HasOrdering(specification))
            {
                throw SpecificationErrors.NotSupported(specification, "applies entity Skip or Take before post-projection OrderBy", "Move Skip and Take after Select(...).OrderBy(...) or SelectMany(...).OrderBy(...).");
            }

            if (HasResultPaging(specification))
            {
                throw SpecificationErrors.NotSupported(specification, "combines entity Skip or Take with post-projection Skip or Take", "Use either entity Skip/Take before Select/SelectMany or post-projection Skip/Take after it, not both.");
            }
        }

        if (!isDistinct && !hasEntityPaging && HasOrdering(specification) && HasEntityOrdering(specification))
        {
            throw SpecificationErrors.NotSupported(specification, "combines entity OrderBy with post-projection OrderBy", "Remove either entity OrderBy or post-projection OrderBy from the specification.");
        }
    }

    internal static IQueryable<TResult> Apply<TResult>(IQueryable<TResult> source, OneOrMany<OrderExpressionInfo<TResult>> steps, object specification)
    {
        if (steps.SingleOrDefault is { } singleOrder)
        {
            if (singleOrder.IsPrimary)
            {
                return singleOrder.ApplyPrimary(source);
            }

            if (singleOrder.IsSecondary)
            {
                throw SpecificationErrors.LeadingThenBy(specification, "ResultOrderExpressions");
            }

            return source;
        }

        if (steps.IsEmpty)
        {
            return source;
        }

        IOrderedQueryable<TResult>? ordered = null;
        var chainCount = 0;
        foreach (var step in steps.List)
        {
            if (step.IsPrimary)
            {
                chainCount++;
                if (chainCount == 2) throw SpecificationErrors.DuplicateOrderChain(specification);
                ordered = step.ApplyPrimary(source);
            }
            else if (step.IsSecondary)
            {
                ordered = step.ApplyThen(ordered ?? throw SpecificationErrors.LeadingThenBy(specification, "ResultOrderExpressions"));
            }
        }

        return ordered ?? source;
    }

    internal static IEnumerable<TResult> Apply<TResult>(IEnumerable<TResult> source, OneOrMany<OrderExpressionInfo<TResult>> steps, object specification)
    {
        if (steps.SingleOrDefault is { } singleOrder)
        {
            if (singleOrder.IsPrimary)
            {
                return singleOrder.ApplyPrimary(source);
            }

            if (singleOrder.IsSecondary)
            {
                throw SpecificationErrors.LeadingThenBy(specification, "ResultOrderExpressions");
            }

            return source;
        }

        if (steps.IsEmpty)
        {
            return source;
        }

        IOrderedEnumerable<TResult>? ordered = null;
        var chainCount = 0;
        foreach (var step in steps.List)
        {
            if (step.IsPrimary)
            {
                chainCount++;
                if (chainCount == 2) throw SpecificationErrors.DuplicateOrderChain(specification);
                ordered = step.ApplyPrimary(source);
            }
            else if (step.IsSecondary)
            {
                ordered = step.ApplyThen(ordered ?? throw SpecificationErrors.LeadingThenBy(specification, "ResultOrderExpressions"));
            }
        }

        return ordered ?? source;
    }

    internal static IQueryable<TResult> ApplyResultPaging<TResult>(IQueryable<TResult> projected, int resultSkip, int resultTake)
    {
        // If skip is 0, avoid adding to the IQueryable, as PaginationEvaluator does.
        if (resultSkip > 0)
        {
            projected = projected.Skip(resultSkip);
        }

        if (resultTake >= 0)
        {
            projected = projected.Take(resultTake);
        }

        return projected;
    }

    internal static IEnumerable<TResult> ApplyResultPaging<TResult>(IEnumerable<TResult> projected, int resultSkip, int resultTake)
    {
        if (resultSkip > 0)
        {
            projected = projected.Skip(resultSkip);
        }

        if (resultTake >= 0)
        {
            projected = projected.Take(resultTake);
        }

        return projected;
    }

    internal static IQueryable<TResult> ApplyPostProjection<T, TResult>(
        IQueryable<T> query,
        ISpecification<T, TResult> specification,
        OneOrMany<OrderExpressionInfo<TResult>> orderSteps)
    {
        var projected = specification.Selector is not null
            ? query.Select(specification.Selector)
            : query.SelectMany(specification.SelectorMany!);

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            projected = projected.Distinct();
        }

        if (!orderSteps.IsEmpty)
        {
            projected = Apply(projected, orderSteps, specification);
        }

        return ApplyResultPaging(projected, specification.ResultSkip, specification.ResultTake);
    }

    internal static IEnumerable<TResult> ApplyPostProjection<T, TResult>(
        IEnumerable<T> source,
        ISpecification<T, TResult> specification,
        OneOrMany<OrderExpressionInfo<TResult>> orderSteps)
    {
        var projected = specification.Selector is not null
            ? source.Select(ProjectionSelectors.Selector(specification))
            : source.SelectMany(ProjectionSelectors.SelectorMany(specification));

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            projected = projected.Distinct();
        }

        if (!orderSteps.IsEmpty)
        {
            projected = Apply(projected, orderSteps, specification);
        }

        return ApplyResultPaging(projected, specification.ResultSkip, specification.ResultTake);
    }
}
