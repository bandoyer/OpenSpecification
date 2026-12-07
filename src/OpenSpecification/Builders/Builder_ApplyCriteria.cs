namespace OpenSpecification;

public static partial class SpecificationBuilderExtensions
{
    /// <summary>
    /// Adds the criteria of another specification, its <c>Where</c> and <c>Search</c> clauses, to this specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="specification">The specification whose criteria to add.</param>
    /// <returns>The updated specification builder.</returns>
    /// <inheritdoc cref="ApplyCriteria{T}(ISpecificationBuilder{T}, ISpecification{T}, bool)" path="/remarks"/>
    /// <exception cref="ArgumentNullException"><paramref name="specification"/> is <see langword="null"/>.</exception>
    public static ISpecificationBuilder<T, TResult> ApplyCriteria<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder,
        ISpecification<T> specification)
    {
        ApplyCriteria((ISpecificationBuilder<T>)builder, specification, true);
        return builder;
    }

    /// <summary>
    /// Adds the criteria of another specification, its <c>Where</c> and <c>Search</c> clauses, to this specification
    /// if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <typeparam name="TResult">The type of the result.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="specification">The specification whose criteria to add.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated specification builder.</returns>
    /// <inheritdoc cref="ApplyCriteria{T}(ISpecificationBuilder{T}, ISpecification{T}, bool)" path="/remarks"/>
    /// <exception cref="ArgumentNullException"><paramref name="specification"/> is <see langword="null"/>.</exception>
    public static ISpecificationBuilder<T, TResult> ApplyCriteria<T, TResult>(
        this ISpecificationBuilder<T, TResult> builder,
        ISpecification<T> specification,
        bool condition)
    {
        ApplyCriteria((ISpecificationBuilder<T>)builder, specification, condition);
        return builder;
    }

    /// <summary>
    /// Adds the criteria of another specification, its <c>Where</c> and <c>Search</c> clauses, to this specification.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="specification">The specification whose criteria to add.</param>
    /// <returns>The updated specification builder.</returns>
    /// <inheritdoc cref="ApplyCriteria{T}(ISpecificationBuilder{T}, ISpecification{T}, bool)" path="/remarks"/>
    /// <exception cref="ArgumentNullException"><paramref name="specification"/> is <see langword="null"/>.</exception>
    public static ISpecificationBuilder<T> ApplyCriteria<T>(
        this ISpecificationBuilder<T> builder,
        ISpecification<T> specification)
        => ApplyCriteria(builder, specification, true);

    /// <summary>
    /// Adds the criteria of another specification, its <c>Where</c> and <c>Search</c> clauses, to this specification
    /// if the condition is true.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="builder">The specification builder.</param>
    /// <param name="specification">The specification whose criteria to add.</param>
    /// <param name="condition">The condition to evaluate.</param>
    /// <returns>The updated specification builder.</returns>
    /// <remarks>
    /// <para>
    /// Only the criteria are added: the other specification's ordering, paging, includes, tracking and query-filter
    /// flags, tags, <c>Distinct</c>, selector, <c>PostProcessingAction</c> and <c>Items</c> are left behind. The other
    /// specification is not changed, and later clauses added to this one don't reach it.
    /// </para>
    /// <para>
    /// The added <c>Search</c> clauses keep their grouping, but their groups get new numbers above <c>1</c> and above
    /// every group this specification has so far, so they are ANDed with this specification's own <c>Search</c>
    /// clauses, including later ones in the default group. A later <c>Search</c> with an explicit group number can
    /// still join an added group.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentNullException"><paramref name="specification"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="specification"/> has <c>Search</c> clauses and no group numbers are left above this
    /// specification's highest group (<see cref="int.MaxValue"/>); nothing is added.
    /// </exception>
    public static ISpecificationBuilder<T> ApplyCriteria<T>(
        this ISpecificationBuilder<T> builder,
        ISpecification<T> specification,
        bool condition)
    {
        ArgumentNullException.ThrowIfNull(specification);
        if (!condition) return builder;

        var target = builder.Specification;

        // Read both lists before adding anything, so a specification can apply its own criteria.
        var whereExpressions = specification.WhereExpressions.ToArray();
        var searchExpressions = specification.SearchCriterias.ToArray();

        // Number the added search groups before adding anything, so a failure leaves this specification unchanged.
        var nextGroup = 1;
        foreach (var searchExpression in target.SearchCriterias)
        {
            if (searchExpression.SearchGroup > nextGroup) nextGroup = searchExpression.SearchGroup;
        }

        // A custom ISpecification<T> may not list its searches sorted by group, so number the groups in ascending order.
        var groups = new Dictionary<int, int>();
        foreach (var group in searchExpressions.Select(x => x.SearchGroup).Distinct().Order())
        {
            if (nextGroup == int.MaxValue)
            {
                throw new InvalidOperationException(
                    $"ApplyCriteria can't give the Search clauses of {specification.GetType().Name} a search group above {nextGroup}, " +
                    "this specification's highest. Use lower search group numbers in this specification's Search calls.");
            }

            groups[group] = ++nextGroup;
        }

        foreach (var whereExpression in whereExpressions)
        {
            target.Add(whereExpression);
        }

        foreach (var searchExpression in searchExpressions)
        {
            target.Add(new SearchExpressionInfo<T>(searchExpression.Selector, searchExpression.SearchTerm, groups[searchExpression.SearchGroup]));
        }

        return builder;
    }
}
