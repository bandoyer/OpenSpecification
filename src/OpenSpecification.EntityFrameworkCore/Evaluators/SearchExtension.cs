using System.Diagnostics;
using System.Reflection;

namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// Extension methods that translate <see cref="SearchExpressionInfo{T}"/> criteria into parameterized EF Core <c>EF.Functions.Like</c> predicates.
/// </summary>
public static class SearchExtension
{
    // We'll name the property Format just so we match the produced SQL query parameter name (in case of interpolated strings).
    private record StringVar(string Format);
    private static readonly PropertyInfo _stringFormatProperty = typeof(StringVar).GetProperty(nameof(StringVar.Format))!;
    private static readonly MemberExpression _functions = Expression.Property(null, typeof(EF).GetProperty(nameof(EF.Functions))!);
    private static readonly MethodInfo _likeMethodInfo = typeof(DbFunctionsExtensions)
        .GetMethod(nameof(DbFunctionsExtensions.Like), [typeof(DbFunctions), typeof(string), typeof(string)])!;

    // It's required so EF can generate parameterized query.
    // In the past I've been creating closures for this, e.g. var patternAsExpression = ((Expression<Func<string>>)(() => pattern)).Body;
    // But, that allocates 168 bytes. So, this is more efficient way.
    private static MemberExpression StringAsExpression(string value)
        => Expression.Property(Expression.Constant(new StringVar(value)), _stringFormatProperty);

    /// <summary>
    /// Applies a single SQL <c>LIKE</c> filter to <paramref name="source"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="source">The queryable source.</param>
    /// <param name="searchExpression">The search expression describing the selector and <c>LIKE</c> pattern.</param>
    /// <returns>The filtered query.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/> or <paramref name="searchExpression"/> is <see langword="null"/>.</exception>
    public static IQueryable<T> ApplySingleLike<T>(this IQueryable<T> source, SearchExpressionInfo<T> searchExpression)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(searchExpression);
        Debug.Assert(_likeMethodInfo is not null);

        var param = searchExpression.Selector.Parameters[0];
        var selectorExpr = searchExpression.Selector.Body;
        var patternExpr = StringAsExpression(searchExpression.SearchTerm);

        var likeExpr = Expression.Call(
            null,
            _likeMethodInfo,
            _functions,
            selectorExpr,
            patternExpr);

        return source.Where(Expression.Lambda<Func<T, bool>>(likeExpr, param));
    }

    /// <summary>
    /// Combines all <paramref name="searchExpressions"/> with logical OR and applies the resulting SQL <c>LIKE</c> predicate to <paramref name="source"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="source">The queryable source.</param>
    /// <param name="searchExpressions">The search expressions belonging to one OR group.</param>
    /// <returns>The filtered query, or <paramref name="source"/> unchanged if <paramref name="searchExpressions"/> is empty.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/> is <see langword="null"/> or <paramref name="searchExpressions"/> contains a <see langword="null"/> element.</exception>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static IQueryable<T> ApplyLikesAsOrGroup<T>(this IQueryable<T> source, ReadOnlySpan<SearchExpressionInfo<T>> searchExpressions)
    {
        ArgumentNullException.ThrowIfNull(source);
        Debug.Assert(_likeMethodInfo is not null);

        Expression? combinedExpr = null;
        ParameterExpression? mainParam = null;
        ParameterReplacerVisitor? visitor = null;

        foreach (var searchExpression in searchExpressions)
        {
            if (searchExpression is null)
            {
                throw new ArgumentNullException(nameof(searchExpressions), "The search expressions collection cannot contain null elements.");
            }

            ApplyLikeAsOrGroup(ref combinedExpr, ref mainParam, ref visitor, searchExpression);
        }

        return combinedExpr is null || mainParam is null
            ? source
            : source.Where(Expression.Lambda<Func<T, bool>>(combinedExpr, mainParam));
    }

    /// <summary>
    /// Combines all <paramref name="searchExpressions"/> with logical OR and applies the resulting SQL <c>LIKE</c> predicate to <paramref name="source"/>.
    /// </summary>
    /// <typeparam name="T">The type of the entity.</typeparam>
    /// <param name="source">The queryable source.</param>
    /// <param name="searchExpressions">The search expressions belonging to one OR group.</param>
    /// <returns>The filtered query, or <paramref name="source"/> unchanged if <paramref name="searchExpressions"/> is empty.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/> or <paramref name="searchExpressions"/> is <see langword="null"/>, or <paramref name="searchExpressions"/> contains a <see langword="null"/> element.</exception>
    public static IQueryable<T> ApplyLikesAsOrGroup<T>(this IQueryable<T> source, IEnumerable<SearchExpressionInfo<T>> searchExpressions)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(searchExpressions);
        Debug.Assert(_likeMethodInfo is not null);

        Expression? combinedExpr = null;
        ParameterExpression? mainParam = null;
        ParameterReplacerVisitor? visitor = null;

        foreach (var searchExpression in searchExpressions)
        {
            if (searchExpression is null)
            {
                throw new ArgumentNullException(nameof(searchExpressions), "The search expressions collection cannot contain null elements.");
            }

            ApplyLikeAsOrGroup(ref combinedExpr, ref mainParam, ref visitor, searchExpression);
        }

        return combinedExpr is null || mainParam is null
            ? source
            : source.Where(Expression.Lambda<Func<T, bool>>(combinedExpr, mainParam));
    }

    private static void ApplyLikeAsOrGroup<T>(
        ref Expression? combinedExpr,
        ref ParameterExpression? mainParam,
        ref ParameterReplacerVisitor? visitor,
        SearchExpressionInfo<T> searchExpression)
    {
        mainParam ??= searchExpression.Selector.Parameters[0];

        var selectorExpr = searchExpression.Selector.Body;
        if (mainParam != searchExpression.Selector.Parameters[0])
        {
            if (visitor is null)
            {
                visitor = new ParameterReplacerVisitor(searchExpression.Selector.Parameters[0], mainParam);
            }
            else
            {
                // If there are more than 2 search items, we want to avoid creating a new visitor instance (saving 32 bytes per instance).
                // We're in a sequential loop, no concurrency issues.
                visitor.Update(searchExpression.Selector.Parameters[0], mainParam);
            }

            selectorExpr = visitor.Visit(selectorExpr);
        }

        var patternExpr = StringAsExpression(searchExpression.SearchTerm);

        var likeExpr = Expression.Call(
            null,
            _likeMethodInfo,
            _functions,
            selectorExpr,
            patternExpr);

        combinedExpr = combinedExpr is null
            ? likeExpr
            : Expression.OrElse(combinedExpr, likeExpr);
    }
}

/// <summary>
/// An <see cref="ExpressionVisitor"/> that substitutes one <see cref="ParameterExpression"/> with another <see cref="Expression"/>.
/// </summary>
public sealed class ParameterReplacerVisitor : ExpressionVisitor
{
    private ParameterExpression _oldParameter;
    private Expression _newExpression;

    /// <summary>
    /// Initializes a new instance of the <see cref="ParameterReplacerVisitor"/> class.
    /// </summary>
    /// <param name="oldParameter">The parameter expression to replace.</param>
    /// <param name="newExpression">The replacement expression.</param>
    /// <exception cref="ArgumentNullException">If <paramref name="oldParameter"/> or <paramref name="newExpression"/> is <see langword="null"/>.</exception>
    public ParameterReplacerVisitor(ParameterExpression oldParameter, Expression newExpression)
    {
        ArgumentNullException.ThrowIfNull(oldParameter);
        ArgumentNullException.ThrowIfNull(newExpression);
        (_oldParameter, _newExpression) = (oldParameter, newExpression);
    }

    internal void Update(ParameterExpression oldParameter, Expression newExpression) =>
        (_oldParameter, _newExpression) = (oldParameter, newExpression);

    /// <inheritdoc/>
    protected override Expression VisitParameter(ParameterExpression node) =>
        node == _oldParameter ? _newExpression : node;
}

