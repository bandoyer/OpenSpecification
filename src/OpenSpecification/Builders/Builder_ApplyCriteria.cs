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

        if (TryGetOwnSearchExpressions(specification, out var ownSearch, out var fallbackSearch))
        {
            if (ownSearch.IsEmpty)
            {
                AddWhereExpressions(target, specification);
                return builder;
            }

            var nextGroup = GetMaxSearchGroup(target);

            if (ownSearch.SingleOrDefault is { } singleSearch)
            {
                if (nextGroup == int.MaxValue)
                {
                    throw CreateSearchGroupOverflowException(specification, nextGroup);
                }

                AddWhereExpressions(target, specification);
                target.Add(new SearchExpressionInfo<T>(singleSearch.Selector, singleSearch.SearchTerm, nextGroup + 1));
                return builder;
            }

            var sourceList = ownSearch.List;
            var searchCount = sourceList.Count;

            // Specification<T>.Add(SearchExpressionInfo<T>) keeps _searchExpressions sorted ascending by SearchGroup.
            var distinctGroups = 1;
            var prevGroup = sourceList[0].SearchGroup;
            for (var i = 1; i < searchCount; i++)
            {
                var group = sourceList[i].SearchGroup;
                if (group != prevGroup)
                {
                    distinctGroups++;
                    prevGroup = group;
                }
            }

            if (nextGroup > int.MaxValue - distinctGroups)
            {
                throw CreateSearchGroupOverflowException(specification, int.MaxValue);
            }

            AddWhereExpressions(target, specification);

            // Safe for self-application (specification == target): every new group is strictly above maxGroup,
            // so AddSorted appends after searchCount without shifting indices 0..searchCount-1.
            var currentSourceGroup = sourceList[0].SearchGroup;
            var mappedGroup = ++nextGroup;
            for (var i = 0; i < searchCount; i++)
            {
                var searchExpression = sourceList[i];
                if (searchExpression.SearchGroup != currentSourceGroup)
                {
                    currentSourceGroup = searchExpression.SearchGroup;
                    mappedGroup = ++nextGroup;
                }

                target.Add(new SearchExpressionInfo<T>(searchExpression.Selector, searchExpression.SearchTerm, mappedGroup));
            }

            return builder;
        }

        if (IsKnownEmpty(fallbackSearch!))
        {
            AddWhereExpressions(target, specification);
            return builder;
        }

        var searchExpressions = fallbackSearch as SearchExpressionInfo<T>[] ?? fallbackSearch!.ToArray();
        if (searchExpressions.Length == 0)
        {
            AddWhereExpressions(target, specification);
            return builder;
        }

        // Number the added search groups before adding anything, so a failure leaves this specification unchanged.
        var fallbackNextGroup = GetMaxSearchGroup(target);

        // A custom ISpecification<T> may not list its searches sorted by group, so number the groups in ascending order.
        var groups = new Dictionary<int, int>();
        foreach (var group in searchExpressions.Select(x => x.SearchGroup).Distinct().Order())
        {
            if (fallbackNextGroup == int.MaxValue)
            {
                throw CreateSearchGroupOverflowException(specification, fallbackNextGroup);
            }

            groups[group] = ++fallbackNextGroup;
        }

        AddWhereExpressions(target, specification);

        for (var i = 0; i < searchExpressions.Length; i++)
        {
            var searchExpression = searchExpressions[i];
            target.Add(new SearchExpressionInfo<T>(searchExpression.Selector, searchExpression.SearchTerm, groups[searchExpression.SearchGroup]));
        }

        return builder;
    }

    private static void AddWhereExpressions<T>(Specification<T> target, ISpecification<T> specification)
    {
        if (TryGetOwnWhereExpressions(specification, out var ownWhere, out var fallbackWhere))
        {
            if (ownWhere.IsEmpty)
            {
                return;
            }

            if (ownWhere.SingleOrDefault is { } singleWhere)
            {
                target.Add(singleWhere);
                return;
            }

            var list = ownWhere.List;
            // Capture count before adding so self-application adds each existing clause once.
            var count = list.Count;
            for (var i = 0; i < count; i++)
            {
                target.Add(list[i]);
            }

            return;
        }

        // Snapshot custom or explicitly re-implemented WhereExpressions before mutating target so
        // views over target.WhereExpressions don't throw Collection was modified and throwing enumerators stay atomic.
        var snapshot = fallbackWhere!.GetType() == typeof(WhereExpressionInfo<T>[])
            ? (WhereExpressionInfo<T>[])fallbackWhere
            : fallbackWhere.ToArray();
        for (var i = 0; i < snapshot.Length; i++)
        {
            target.Add(snapshot[i]);
        }
    }

    private static bool TryGetOwnWhereExpressions<T>(
        ISpecification<T> specification,
        out OneOrMany<WhereExpressionInfo<T>> ownWhere,
        out IEnumerable<WhereExpressionInfo<T>>? fallbackWhere)
    {
        if (specification is Specification<T> sourceSpec)
        {
            if (sourceSpec.IsExactBuiltInType)
            {
                ownWhere = sourceSpec.OneOrManyWhereExpressions;
                fallbackWhere = null;
                return true;
            }

            var interfaceWhere = specification.WhereExpressions;
            if (ReferenceEquals(interfaceWhere, sourceSpec.WhereExpressions))
            {
                ownWhere = sourceSpec.OneOrManyWhereExpressions;
                fallbackWhere = null;
                return true;
            }

            ownWhere = default;
            fallbackWhere = interfaceWhere;
            return false;
        }

        ownWhere = default;
        fallbackWhere = specification.WhereExpressions;
        return false;
    }

    private static bool TryGetOwnSearchExpressions<T>(
        ISpecification<T> specification,
        out OneOrMany<SearchExpressionInfo<T>> ownSearch,
        out IEnumerable<SearchExpressionInfo<T>>? fallbackSearch)
    {
        if (specification is Specification<T> sourceSpec)
        {
            if (sourceSpec.IsExactBuiltInType)
            {
                ownSearch = sourceSpec.OneOrManySearchExpressions;
                fallbackSearch = null;
                return true;
            }

            var interfaceSearch = specification.SearchCriterias;
            if (ReferenceEquals(interfaceSearch, sourceSpec.SearchCriterias))
            {
                ownSearch = sourceSpec.OneOrManySearchExpressions;
                fallbackSearch = null;
                return true;
            }

            ownSearch = default;
            fallbackSearch = interfaceSearch;
            return false;
        }

        ownSearch = default;
        fallbackSearch = specification.SearchCriterias;
        return false;
    }

    private static bool IsKnownEmpty<TItem>(IEnumerable<TItem> sequence)
        => ReferenceEquals(sequence, Enumerable.Empty<TItem>())
            || sequence is ICollection<TItem> { Count: 0 }
            || sequence is IReadOnlyCollection<TItem> { Count: 0 };

    private static int GetMaxSearchGroup<T>(Specification<T> target)
    {
        var maxGroup = 1;
        var searches = target.OneOrManySearchExpressions;
        if (searches.IsEmpty)
        {
            return maxGroup;
        }

        if (searches.SingleOrDefault is { } single)
        {
            return single.SearchGroup > maxGroup ? single.SearchGroup : maxGroup;
        }

        var list = searches.List;
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].SearchGroup > maxGroup)
            {
                maxGroup = list[i].SearchGroup;
            }
        }

        return maxGroup;
    }

    private static InvalidOperationException CreateSearchGroupOverflowException<T>(ISpecification<T> specification, int highestGroup)
        => new(
            $"ApplyCriteria can't give the Search clauses of {specification.GetType().Name} a search group above {highestGroup}, " +
            "this specification's highest. Use lower search group numbers in this specification's Search calls.");
}
