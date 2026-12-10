namespace OpenSpecification;

/// <summary>
/// Extension methods for specifications.
/// </summary>
public static class SpecificationExtensions
{
    /// <summary>
    /// Creates a new specification by applying a projection specification to the current specification.
    /// </summary>
    /// <remarks>
    /// <para>This method clones the source specification and applies the projection specification's select
    /// statements, post-projection ordering, post-projection <c>Skip</c>/<c>Take</c>, <c>GroupBy</c> plan, and
    /// projection-level <c>PostProcessingAction</c> to create a new specification. The input specifications remain unchanged.</para>
    /// <para>The new specification's <c>IsDistinct</c> is <paramref name="projectionSpec"/>'s, replacing <paramref name="source"/>'s.
    /// On <paramref name="source"/>, <c>Distinct()</c> removes duplicate entities before projection; on the new projection
    /// specification it would remove duplicate projected values instead, so keeping it would merge rows that differ only
    /// in columns the projection drops. Call <c>Distinct()</c> on <paramref name="projectionSpec"/> to deduplicate the projected values.</para>
    /// <para>When <paramref name="source"/> or <paramref name="projectionSpec"/> is a subclass that explicitly re-implements
    /// <see cref="ISpecification{T}"/> or <see cref="ISpecification{T, TResult}"/> members, those interface values are copied onto
    /// the returned specification. Because <c>IsGrouped</c> on the returned <see cref="Specification{T, TResult}"/> reflects whether
    /// a <c>GroupBy</c> plan was configured through <c>Query.GroupBy(...)</c>, an explicit <c>IsGrouped =&gt; true</c> re-implementation
    /// without a <c>GroupBy</c> plan is not preserved (evaluating such a specification directly is also unsupported).</para>
    /// </remarks>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="source">The source specification to which the projection will be applied. Cannot be <see langword="null"/>.</param>
    /// <param name="projectionSpec">The projection specification that defines the transformation to apply to the source specification. Cannot be
    /// <see langword="null"/>.</param>
    /// <returns>A new <see cref="Specification{T, TResult}"/> that represents the result of applying the projection to the
    /// source specification.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="source"/> or <paramref name="projectionSpec"/> is <see langword="null"/>.</exception>
    public static Specification<T, TResult> WithProjectionOf<T, TResult>(this Specification<T> source, Specification<T, TResult> projectionSpec)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(projectionSpec);

        var newSpec = source.Clone<TResult>();
        if (projectionSpec.IsExactBuiltInType)
        {
            newSpec.Selector = projectionSpec.Selector;
            newSpec.SelectorMany = projectionSpec.SelectorMany;
            newSpec.PostProcessingAction = projectionSpec.PostProcessingAction;
            newSpec.IsDistinct = projectionSpec.IsDistinct;
            newSpec.GroupByPlan = projectionSpec.GroupByPlan?.Clone();
            newSpec.SetResultOrderSteps(projectionSpec.CloneResultOrderSteps());
            newSpec.CopyResultPagingFrom(projectionSpec);
            return newSpec;
        }

        ISpecification<T, TResult> projInterface = projectionSpec;
        newSpec.Selector = projInterface.Selector;
        newSpec.SelectorMany = projInterface.SelectorMany;
        newSpec.PostProcessingAction = projInterface.PostProcessingAction;
        newSpec.IsDistinct = projInterface.IsDistinct;
        newSpec.GroupByPlan = projectionSpec.GroupByPlan?.Clone();
        if (Specification<T, TResult>.TryGetOwnResultOrderExpressions(projectionSpec, out var ownResultOrders, out var fallbackResultOrders))
        {
            newSpec.SetResultOrderSteps(ownResultOrders.Clone());
        }
        else if (fallbackResultOrders is not null)
        {
            var steps = new OneOrMany<OrderExpressionInfo<TResult>>();
            foreach (var step in fallbackResultOrders)
            {
                steps.Add(step);
            }

            newSpec.SetResultOrderSteps(steps);
        }

        newSpec.CopyResultPagingFrom(projectionSpec);
        return newSpec;
    }

    /// <summary>
    /// Returns a one-line summary of the clauses <paramref name="specification"/> defines, for logs, telemetry, and test
    /// failure messages.
    /// <para>
    /// Delegates to <see cref="Specification{T}.Describe()"/> when <paramref name="specification"/> derives from
    /// <see cref="Specification{T}"/>, and formats the interface properties in the same fixed pipeline order for custom
    /// <see cref="ISpecification{T}"/> and <see cref="ISpecification{T, TResult}"/> implementations.
    /// </para>
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="specification">The specification to describe. Cannot be <see langword="null"/>.</param>
    /// <returns>The summary of the specification's clauses.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="specification"/> is <see langword="null"/>.</exception>
    public static string Describe<T>(this ISpecification<T> specification)
    {
        ArgumentNullException.ThrowIfNull(specification);

        return specification is Specification<T> concrete
            ? concrete.Describe()
            : Specification<T>.DescribeCustom(specification);
    }
}
