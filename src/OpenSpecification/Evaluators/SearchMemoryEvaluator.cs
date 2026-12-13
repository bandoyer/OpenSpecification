using System.Diagnostics;
using System.Runtime.InteropServices;

namespace OpenSpecification;

/// <summary>
/// Represents an in-memory evaluator for search expressions.
/// </summary>
public class SearchMemoryEvaluator : IInMemoryEvaluator
{
    /// <summary>
    /// Gets the singleton instance of the <see cref="SearchMemoryEvaluator"/> class.
    /// </summary>
    public static SearchMemoryEvaluator Instance { get; } = new SearchMemoryEvaluator();
    private SearchMemoryEvaluator() { }

    /// <inheritdoc/>
    public bool AppliesTo(SpecificationEvaluationStage stage)
        => stage is SpecificationEvaluationStage.Full or SpecificationEvaluationStage.CriteriaOnly or SpecificationEvaluationStage.ProjectionInput;

    /// <inheritdoc/>
    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification)
    {
        if (specification is Specification<T> builtIn)
        {
            var ownSearch = builtIn.OneOrManySearchExpressions;
            if (ownSearch.IsEmpty) return query;

            if (ownSearch.SingleOrDefault is { } searchExpression)
            {
                searchExpression.EnsurePatternValidated();
                return new SpecSingleLikeIterator<T>(query, searchExpression);
            }

            var list = ownSearch.List;
            var span = CollectionsMarshal.AsSpan(list);
            for (var i = 0; i < span.Length; i++)
            {
                span[i].EnsurePatternValidated();
            }

            // The search expressions are already sorted by SearchGroup.
            return new SpecLikeIterator<T>(query, list);
        }

        var fallbackSearch = specification.SearchCriterias;
        if (fallbackSearch is null) return query;

        // Fallback for custom ISpecification<T> implementations.
        return Fallback(query, fallbackSearch);

        static IEnumerable<T> Fallback(IEnumerable<T> query, IEnumerable<SearchExpressionInfo<T>> searchCriterias)
        {
            foreach (var searchGroup in searchCriterias.GroupBy(x => x.SearchGroup))
            {
                foreach (var criteria in searchGroup)
                {
                    criteria.EnsurePatternValidated();
                }

                query = query.Where(x => searchGroup.Any(c => c.SelectorFunc(x)?.LikeValidated(c.SearchTerm) ?? false));
            }
            return query;
        }
    }


    private sealed class SpecSingleLikeIterator<TSource> : Iterator<TSource>
    {
        private readonly IEnumerable<TSource> _source;
        private readonly SearchExpressionInfo<TSource> _searchExpression;

        private IEnumerator<TSource>? _enumerator;

        public SpecSingleLikeIterator(IEnumerable<TSource> source, SearchExpressionInfo<TSource> searchExpression)
        {
            _source = source;
            _searchExpression = searchExpression;
        }

        public override Iterator<TSource> Clone()
            => new SpecSingleLikeIterator<TSource>(_source, _searchExpression);

        public override void Dispose()
        {
            if (_enumerator is not null)
            {
                _enumerator.Dispose();
                _enumerator = null;
            }
            base.Dispose();
        }

        public override bool MoveNext()
        {
            switch (_state)
            {
                case 1:
                    _enumerator = _source.GetEnumerator();
                    _state = 2;
                    goto case 2;
                case 2:
                    Debug.Assert(_enumerator is not null);
                    var searchExpression = _searchExpression;
                    while (_enumerator!.MoveNext())
                    {
                        TSource sourceItem = _enumerator.Current;
                        if (searchExpression.SelectorFunc(sourceItem)?.LikeValidated(searchExpression.SearchTerm) ?? false)
                        {
                            _current = sourceItem;
                            return true;
                        }
                    }

                    Dispose();
                    break;
            }

            return false;
        }
    }

    private sealed class SpecLikeIterator<TSource> : Iterator<TSource>
    {
        private readonly IEnumerable<TSource> _source;
        private readonly List<SearchExpressionInfo<TSource>> _searchExpressions;

        private IEnumerator<TSource>? _enumerator;

        public SpecLikeIterator(IEnumerable<TSource> source, List<SearchExpressionInfo<TSource>> searchExpressions)
        {
            _source = source;
            _searchExpressions = searchExpressions;
        }

        public override Iterator<TSource> Clone()
            => new SpecLikeIterator<TSource>(_source, _searchExpressions);

        public override void Dispose()
        {
            if (_enumerator is not null)
            {
                _enumerator.Dispose();
                _enumerator = null;
            }
            base.Dispose();
        }

        public override bool MoveNext()
        {
            switch (_state)
            {
                case 1:
                    var span = CollectionsMarshal.AsSpan(_searchExpressions);
                    for (var i = 0; i < span.Length; i++)
                    {
                        span[i].EnsurePatternValidated();
                    }
                    _enumerator = _source.GetEnumerator();
                    _state = 2;
                    goto case 2;
                case 2:
                    Debug.Assert(_enumerator is not null);
                    var searchExpressions = _searchExpressions;
                    while (_enumerator!.MoveNext())
                    {
                        TSource sourceItem = _enumerator.Current;
                        if (IsValid(sourceItem, searchExpressions))
                        {
                            _current = sourceItem;
                            return true;
                        }
                    }

                    Dispose();
                    break;
            }

            return false;
        }

        private static bool IsValid<T>(T sourceItem, List<SearchExpressionInfo<T>> list)
        {
            var span = CollectionsMarshal.AsSpan(list);
            var groupStart = 0;
            for (var i = 1; i <= span.Length; i++)
            {
                // If we reached the end of the span or the group has changed, we slice and process the group.
                if (i == span.Length || span[i].SearchGroup != span[groupStart].SearchGroup)
                {
                    if (!IsValidInOrGroup(sourceItem, span[groupStart..i]))
                    {
                        return false;
                    }
                    groupStart = i;
                }
            }
            return true;

            static bool IsValidInOrGroup(T sourceItem, ReadOnlySpan<SearchExpressionInfo<T>> group)
            {
                foreach (var item in group)
                {
                    item.EnsurePatternValidated();
                    if (item.SelectorFunc(sourceItem)?.LikeValidated(item.SearchTerm) ?? false)
                    {
                        return true;
                    }
                }
                return false;
            }
        }
    }
}
