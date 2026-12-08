namespace OpenSpecification;

internal static class ResultOrderHelper
{
    internal static bool HasOrdering<T, TResult>(ISpecification<T, TResult> specification)
    {
        var expressions = specification.ResultOrderExpressions;
        return OwnSpecification(specification, expressions) is { } spec
            ? spec.HasResultOrdering
            : expressions.Any(static step => step.IsPrimary);
    }

    // The post-projection ordering comes from ISpecification<T, TResult>.ResultOrderExpressions, read once. A
    // Specification<T, TResult> that doesn't re-implement it returns its own steps without copying them.
    internal static OneOrMany<OrderExpressionInfo<TResult>> GetSteps<T, TResult>(ISpecification<T, TResult> specification)
    {
        var expressions = specification.ResultOrderExpressions;
        if (OwnSpecification(specification, expressions) is { } spec)
        {
            return spec.OneOrManyResultOrderSteps;
        }

        var steps = new OneOrMany<OrderExpressionInfo<TResult>>();
        foreach (var step in expressions)
        {
            steps.Add(step);
        }

        return steps;
    }

    // The Specification<T, TResult> whose interface ResultOrderExpressions are its own, or null for a hand-written
    // specification or a subclass that re-implements the member.
    private static Specification<T, TResult>? OwnSpecification<T, TResult>(ISpecification<T, TResult> specification, IEnumerable<OrderExpressionInfo<TResult>> expressions)
        => specification is Specification<T, TResult> spec && ReferenceEquals(expressions, spec.ResultOrderExpressions) ? spec : null;

    internal static bool HasEntityOrdering<T>(ISpecification<T> specification)
        => specification is Specification<T> spec
            ? !spec.OneOrManyOrderExpressions.IsEmpty
            : specification.OrderExpressions.Any();

    internal static void ValidateNonGroupedProjection<T, TResult>(ISpecification<T, TResult> specification)
    {
        var hasEntityOrdering = HasEntityOrdering(specification);
        if (!hasEntityOrdering)
        {
            return;
        }

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            throw SpecificationErrors.NotSupported(specification, "orders entities before a distinct projection", "Remove OrderBy from the specification.");
        }

        if (HasOrdering(specification))
        {
            throw SpecificationErrors.NotSupported(specification, "combines entity OrderBy with post-projection OrderBy", "Remove either entity OrderBy or post-projection OrderBy from the specification.");
        }
    }

    internal static IQueryable<TResult> Apply<TResult>(IQueryable<TResult> source, OneOrMany<OrderExpressionInfo<TResult>> steps, object specification)
    {
        if (steps.SingleOrDefault is { } singleOrder)
        {
            return singleOrder.IsPrimary ? singleOrder.ApplyPrimary(source) : source;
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
            else if (ordered is not null)
            {
                ordered = step.ApplyThen(ordered);
            }
        }

        return ordered ?? source;
    }

    internal static IEnumerable<TResult> Apply<TResult>(IEnumerable<TResult> source, OneOrMany<OrderExpressionInfo<TResult>> steps, object specification)
    {
        if (steps.SingleOrDefault is { } singleOrder)
        {
            return singleOrder.IsPrimary ? singleOrder.ApplyPrimary(source) : source;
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
            else if (ordered is not null)
            {
                ordered = step.ApplyThen(ordered);
            }
        }

        return ordered ?? source;
    }

    internal static IQueryable<TResult> ApplyPostProjection<T, TResult>(IQueryable<T> query, ISpecification<T, TResult> specification)
    {
        var projected = specification.Selector is not null
            ? query.Select(specification.Selector)
            : query.SelectMany(specification.SelectorMany!);

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            projected = projected.Distinct();
        }

        var orderSteps = GetSteps(specification);
        if (!orderSteps.IsEmpty)
        {
            projected = Apply(projected, orderSteps, specification);
        }

        // If skip is 0, avoid adding to the IQueryable, as PaginationEvaluator does.
        if (specification.Skip > 0)
        {
            projected = projected.Skip(specification.Skip);
        }

        if (specification.Take >= 0)
        {
            projected = projected.Take(specification.Take);
        }

        return projected;
    }

    internal static IEnumerable<TResult> ApplyPostProjection<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification)
    {
        var projected = specification.Selector is not null
            ? source.Select(ProjectionSelectors.Selector(specification))
            : source.SelectMany(ProjectionSelectors.SelectorMany(specification));

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            projected = projected.Distinct();
        }

        var orderSteps = GetSteps(specification);
        if (!orderSteps.IsEmpty)
        {
            projected = Apply(projected, orderSteps, specification);
        }

        if (specification.Skip > 0)
        {
            projected = projected.Skip(specification.Skip);
        }

        if (specification.Take >= 0)
        {
            projected = projected.Take(specification.Take);
        }

        return projected;
    }
}
