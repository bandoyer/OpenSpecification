namespace OpenSpecification;

internal static class ResultOrderHelper
{
    internal static bool HasOrdering<TResult>(OneOrMany<OrderExpressionInfo<TResult>> steps)
        => !steps.IsEmpty;

    internal static bool HasOrdering<T, TResult>(ISpecification<T, TResult> specification)
        => specification is Specification<T, TResult> builtIn
            ? !builtIn.OneOrManyResultOrderSteps.IsEmpty
            : specification.ResultOrderExpressions?.Any() == true;

    internal static OneOrMany<OrderExpressionInfo<TResult>> GetSteps<T, TResult>(ISpecification<T, TResult> specification)
        => specification is Specification<T, TResult> builtIn
            ? builtIn.OneOrManyResultOrderSteps
            : OrderChain.Collect(specification.ResultOrderExpressions);

    internal static bool HasEntityOrdering<T>(ISpecification<T> specification)
        => specification is Specification<T> builtIn
            ? !builtIn.OneOrManyOrderExpressions.IsEmpty
            : specification.OrderExpressions?.Any() == true;

    internal static bool HasEntityPaging<T>(ISpecification<T> specification)
        => specification.GetSkip() >= 0 || specification.GetTake() >= 0;

    internal static bool HasResultPaging<T, TResult>(ISpecification<T, TResult> specification)
        => specification.GetResultSkip() >= 0 || specification.GetResultTake() >= 0;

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
        var projected = specification.GetSelector() is { } selector
            ? query.Select(selector)
            : query.SelectMany(specification.GetSelectorMany()!);

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            projected = projected.Distinct();
        }

        projected = OrderChain.Apply(projected, orderSteps, specification, "ResultOrderExpressions");

        return ApplyResultPaging(projected, specification.GetResultSkip(), specification.GetResultTake());
    }

    internal static IEnumerable<TResult> ApplyPostProjection<T, TResult>(
        IEnumerable<T> source,
        ISpecification<T, TResult> specification,
        OneOrMany<OrderExpressionInfo<TResult>> orderSteps)
    {
        var projected = specification.GetSelector() is not null
            ? source.Select(ProjectionSelectors.Selector(specification))
            : source.SelectMany(ProjectionSelectors.SelectorMany(specification));

        if (DistinctEvaluator.IsDistinctSpecification(specification))
        {
            projected = projected.Distinct();
        }

        projected = OrderChain.Apply(projected, orderSteps, specification, "ResultOrderExpressions");

        return ApplyResultPaging(projected, specification.GetResultSkip(), specification.GetResultTake());
    }
}
