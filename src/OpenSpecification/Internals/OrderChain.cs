namespace OpenSpecification;

internal static class OrderChain
{
    internal static OneOrMany<OrderExpressionInfo<T>> Collect<T>(IEnumerable<OrderExpressionInfo<T>>? expressions)
    {
        var steps = new OneOrMany<OrderExpressionInfo<T>>();
        if (expressions is not null)
        {
            foreach (var step in expressions) steps.Add(step);
        }

        return steps;
    }

    internal static IQueryable<T> Apply<T>(
        IQueryable<T> source,
        OneOrMany<OrderExpressionInfo<T>> steps,
        object specification,
        string orderSource)
    {
        if (steps.IsEmpty)
        {
            return source;
        }

        if (steps.SingleOrDefault is { } single)
        {
            return single.IsPrimary
                ? single.ApplyPrimary(source)
                : throw SpecificationErrors.LeadingThenBy(specification, orderSource);
        }

        IOrderedQueryable<T>? ordered = null;
        foreach (var step in steps.List)
        {
            if (step.IsPrimary)
            {
                if (ordered is not null)
                {
                    throw SpecificationErrors.DuplicateOrderChain(specification);
                }

                ordered = step.ApplyPrimary(source);
            }
            else
            {
                ordered = step.ApplyThen(ordered ?? throw SpecificationErrors.LeadingThenBy(specification, orderSource));
            }
        }

        return ordered ?? source;
    }

    internal static IEnumerable<T> Apply<T>(
        IEnumerable<T> source,
        OneOrMany<OrderExpressionInfo<T>> steps,
        object specification,
        string orderSource)
    {
        if (steps.IsEmpty)
        {
            return source;
        }

        if (steps.SingleOrDefault is { } single)
        {
            return single.IsPrimary
                ? single.ApplyPrimary(source)
                : throw SpecificationErrors.LeadingThenBy(specification, orderSource);
        }

        IOrderedEnumerable<T>? ordered = null;
        foreach (var step in steps.List)
        {
            if (step.IsPrimary)
            {
                if (ordered is not null)
                {
                    throw SpecificationErrors.DuplicateOrderChain(specification);
                }

                ordered = step.ApplyPrimary(source);
            }
            else
            {
                ordered = step.ApplyThen(ordered ?? throw SpecificationErrors.LeadingThenBy(specification, orderSource));
            }
        }

        return ordered ?? source;
    }
}
