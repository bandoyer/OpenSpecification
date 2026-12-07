using Microsoft.EntityFrameworkCore.Query;
using OpenSpecification.Paging;

namespace OpenSpecification.EntityFrameworkCore;

public static class DbSetExtensions
{
    public static async Task<List<TSource>> ToListAsync<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        var result = await SpecificationEvaluator.Default.GetQuery(source, specification).ToListAsync(cancellationToken);

        return specification.PostProcessingAction is null
            ? result
            : specification.PostProcessingAction(result).AsList();
    }

    public static async Task<List<TResult>> ToListAsync<TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureEntityActionNotSet(specification, nameof(ToListAsync));

        var result = await SpecificationEvaluator.Default.GetQuery(source, specification).ToListAsync(cancellationToken);

        return specification.PostProcessingAction is null
            ? result
            : specification.PostProcessingAction(result).AsList();
    }

    public static async Task<IEnumerable<TSource>> ToEnumerableAsync<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        var result = await SpecificationEvaluator.Default.GetQuery(source, specification).ToListAsync(cancellationToken);

        return specification.PostProcessingAction is null
            ? result
            : specification.PostProcessingAction(result);
    }

    public static async Task<IEnumerable<TResult>> ToEnumerableAsync<TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureEntityActionNotSet(specification, nameof(ToEnumerableAsync));

        var result = await SpecificationEvaluator.Default.GetQuery(source, specification).ToListAsync(cancellationToken);

        return specification.PostProcessingAction is null
            ? result
            : specification.PostProcessingAction(result);
    }

    public static async Task<TSource?> FirstOrDefaultAsync<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification).FirstOrDefaultAsync(cancellationToken);
    }

    public static async Task<TResult?> FirstOrDefaultAsync<TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification).FirstOrDefaultAsync(cancellationToken);
    }

    public static async Task<TSource?> SingleOrDefaultAsync<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification).SingleOrDefaultAsync(cancellationToken);
    }

    public static async Task<TResult?> SingleOrDefaultAsync<TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification).SingleOrDefaultAsync(cancellationToken);
    }

    public static async Task<int> CountAsync<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly).CountAsync(cancellationToken);
    }

    public static async Task<bool> AnyAsync<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly).AnyAsync(cancellationToken);
    }

    /// <summary>
    /// Returns how many projected results the <paramref name="specification"/> yields, as
    /// <see cref="IReadRepositoryBase{T}.CountAsync{TResult}(ISpecification{T, TResult}, CancellationToken)"/> does: the
    /// number <c>ToPagedListAsync</c> reports as <see cref="Pagination.TotalItems"/>. Specifications defining a
    /// <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before executing SQL.
    /// </summary>
    /// <typeparam name="TSource">The type of the entities.</typeparam>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="source">The entities to query.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>A task whose result contains the number of projected results.</returns>
    public static async Task<int> CountAsync<TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
        return await PagedQuery.CountAsync(SpecificationEvaluator.Default.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly), specification, cancellationToken);
    }

    /// <summary>
    /// Returns whether the <paramref name="specification"/> yields any projected result, as
    /// <see cref="IReadRepositoryBase{T}.AnyAsync{TResult}(ISpecification{T, TResult}, CancellationToken)"/> does.
    /// Specifications defining a <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before executing SQL.
    /// </summary>
    /// <typeparam name="TSource">The type of the entities.</typeparam>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="source">The entities to query.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>A task whose result contains true if the specification yields any projected result; otherwise, false.</returns>
    public static async Task<bool> AnyAsync<TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
        return await PagedQuery.AnyAsync(SpecificationEvaluator.Default.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly), specification, cancellationToken);
    }

    public static IAsyncEnumerable<TSource> AsAsyncEnumerable<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return SpecificationEvaluator.Default.GetQuery(source, specification).AsAsyncEnumerable();
    }

    public static IAsyncEnumerable<TResult> AsAsyncEnumerable<TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return SpecificationEvaluator.Default.GetQuery(source, specification).AsAsyncEnumerable();
    }

    /// <summary>
    /// Counts the entities that match the <paramref name="specification"/>'s criteria, then returns the page of them that
    /// <paramref name="filter"/> asks for, with the page's details. An out-of-range page or page size is clamped to the pages that exist, as
    /// <see cref="Pagination.Create"/> says.
    /// <para>
    /// The count evaluates the criteria only, as CountAsync does. The page applies the rest of the specification too.
    /// Specifications defining a <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before executing SQL.
    /// </para>
    /// </summary>
    /// <param name="source">The entities to query.</param>
    /// <param name="specification">The encapsulated query logic. It can't have Skip, Take, or a PostProcessingAction.</param>
    /// <param name="filter">The page and page size the caller asks for.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>A task whose result contains the page and its details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/>, <paramref name="specification"/>, or <paramref name="filter"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> has Skip or Take.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>.</exception>
    /// <remarks>The default page size and the page size limit are <see cref="PaginationSettings.Default"/>'s.</remarks>
    public static Task<PagedResult<TSource>> ToPagedListAsync<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      IPagingFilter filter,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        return ToPagedListAsync(source, specification, filter, PaginationSettings.Default, cancellationToken);
    }

    /// <summary>
    /// Counts the entities that match the <paramref name="specification"/>'s criteria, then returns the page of them that
    /// <paramref name="filter"/> asks for, with the page's details. An out-of-range page or page size is clamped to the pages that exist, as
    /// <see cref="Pagination.Create"/> says.
    /// <para>
    /// The count evaluates the criteria only, as CountAsync does. The page applies the rest of the specification too.
    /// Specifications defining a <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before executing SQL.
    /// </para>
    /// </summary>
    /// <param name="source">The entities to query.</param>
    /// <param name="specification">The encapsulated query logic. It can't have Skip, Take, or a PostProcessingAction.</param>
    /// <param name="filter">The page and page size the caller asks for.</param>
    /// <param name="settings">The default page size and the page size limit.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>A task whose result contains the page and its details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/>, <paramref name="specification"/>, <paramref name="filter"/>, or <paramref name="settings"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> has Skip or Take.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>.</exception>
    public static async Task<PagedResult<TSource>> ToPagedListAsync<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      IPagingFilter filter,
      PaginationSettings settings,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        specification.EnsurePageable(filter, settings, nameof(ToPagedListAsync));
        var evaluator = SpecificationEvaluator.Default;
        return await PagedQuery.ToPagedResultAsync(evaluator.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly), evaluator.GetQuery(source, specification), filter, settings, cancellationToken);
    }

    /// <summary>
    /// Counts the results that match the <paramref name="specification"/>'s criteria, then returns the page of its
    /// projections that <paramref name="filter"/> asks for, with the page's details. An out-of-range page or page size is clamped to the pages that exist, as
    /// <see cref="Pagination.Create"/> says.
    /// <para>
    /// The count evaluates the criteria only, as CountAsync does. For a SelectMany, it counts the flattened results;
    /// for a GroupBy, it counts the surviving groups; and when Distinct is enabled it counts the distinct projected
    /// results, which are what the pages hold. The page applies the rest of the specification too. Specifications defining
    /// an entity-level or projection-level <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before executing SQL.
    /// </para>
    /// </summary>
    /// <typeparam name="TSource">The type of the entities.</typeparam>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="source">The entities to query.</param>
    /// <param name="specification">The encapsulated query logic. It can't have Skip, Take, or a PostProcessingAction.</param>
    /// <param name="filter">The page and page size the caller asks for.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>A task whose result contains the page and its details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/>, <paramref name="specification"/>, or <paramref name="filter"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> has Skip or Take.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>.</exception>
    /// <remarks>The default page size and the page size limit are <see cref="PaginationSettings.Default"/>'s.</remarks>
    public static Task<PagedResult<TResult>> ToPagedListAsync<TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      IPagingFilter filter,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        return ToPagedListAsync(source, specification, filter, PaginationSettings.Default, cancellationToken);
    }

    /// <summary>
    /// Counts the results that match the <paramref name="specification"/>'s criteria, then returns the page of its
    /// projections that <paramref name="filter"/> asks for, with the page's details. An out-of-range page or page size is clamped to the pages that exist, as
    /// <see cref="Pagination.Create"/> says.
    /// <para>
    /// The count evaluates the criteria only, as CountAsync does. For a SelectMany, it counts the flattened results;
    /// for a GroupBy, it counts the surviving groups; and when Distinct is enabled it counts the distinct projected
    /// results, which are what the pages hold. The page applies the rest of the specification too. Specifications defining
    /// an entity-level or projection-level <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before executing SQL.
    /// </para>
    /// </summary>
    /// <typeparam name="TSource">The type of the entities.</typeparam>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="source">The entities to query.</param>
    /// <param name="specification">The encapsulated query logic. It can't have Skip, Take, or a PostProcessingAction.</param>
    /// <param name="filter">The page and page size the caller asks for.</param>
    /// <param name="settings">The default page size and the page size limit.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>A task whose result contains the page and its details.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/>, <paramref name="specification"/>, <paramref name="filter"/>, or <paramref name="settings"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> has Skip or Take.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>.</exception>
    public static async Task<PagedResult<TResult>> ToPagedListAsync<TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      IPagingFilter filter,
      PaginationSettings settings,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        specification.EnsurePageable(filter, settings, nameof(ToPagedListAsync));
        var evaluator = SpecificationEvaluator.Default;
        return await PagedQuery.ToPagedResultAsync(evaluator.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly), evaluator.GetQuery(source, specification), specification, filter, settings, cancellationToken);
    }

    /// <summary>
    /// Deletes all entities of <typeparamref name="TSource" /> that match the <paramref name="specification" /> directly
    /// in the database without loading them into the change tracker.
    /// <para>
    /// Evaluates the full specification (including <c>Where</c>, <c>Search</c>, <c>OrderBy</c>, <c>Skip</c>, <c>Take</c>,
    /// <c>IgnoreQueryFilters</c>, and <c>TagWith</c>). Specifications defining a <c>PostProcessingAction</c> throw
    /// <see cref="NotSupportedException"/> before executing SQL.
    /// </para>
    /// </summary>
    /// <typeparam name="TSource">The type of the entities.</typeparam>
    /// <param name="source">The entities to delete from.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the total number of rows deleted in the database.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source" /> or <paramref name="specification" /> is <see langword="null" />.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification" /> is a projection specification (<see cref="ISpecification{T, TResult}" />) or defines a <c>PostProcessingAction</c>.</exception>
    public static async Task<int> ExecuteDeleteAsync<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(ExecuteDeleteAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        return await SpecificationEvaluator.Default.GetQuery(source, specification).ExecuteDeleteAsync(cancellationToken);
    }

    /// <summary>
    /// Updates all entities of <typeparamref name="TSource" /> that match the <paramref name="specification" /> directly
    /// in the database without loading them into the change tracker.
    /// <para>
    /// Evaluates the full specification (including <c>Where</c>, <c>Search</c>, <c>OrderBy</c>, <c>Skip</c>, <c>Take</c>,
    /// <c>IgnoreQueryFilters</c>, and <c>TagWith</c>). Specifications defining a <c>PostProcessingAction</c> throw
    /// <see cref="NotSupportedException"/> before executing SQL.
    /// </para>
    /// </summary>
    /// <typeparam name="TSource">The type of the entities.</typeparam>
    /// <param name="source">The entities to update.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="setPropertyCalls">A collection of set property statements specifying properties to update.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the total number of rows updated in the database.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source" />, <paramref name="specification" />, or <paramref name="setPropertyCalls" /> is <see langword="null" />.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification" /> is a projection specification (<see cref="ISpecification{T, TResult}" />) or defines a <c>PostProcessingAction</c>.</exception>
    public static async Task<int> ExecuteUpdateAsync<TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      Action<UpdateSettersBuilder<TSource>> setPropertyCalls,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(setPropertyCalls);
        PostProcessingGuard.EnsureNotSet(specification, nameof(ExecuteUpdateAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        return await SpecificationEvaluator.Default.GetQuery(source, specification).ExecuteUpdateAsync(setPropertyCalls, cancellationToken);
    }

    public static IQueryable<TSource> WithSpecification<TSource>(
      this IQueryable<TSource> source,
      ISpecification<TSource> specification,
      ISpecificationEvaluator? evaluator = null)
      where TSource : class
    {
        evaluator ??= SpecificationEvaluator.Default;
        return evaluator.GetQuery(source, specification);
    }

    public static IQueryable<TResult> WithSpecification<TSource, TResult>(
      this IQueryable<TSource> source,
      ISpecification<TSource, TResult> specification,
      ISpecificationEvaluator? evaluator = null)
      where TSource : class
    {
        evaluator ??= SpecificationEvaluator.Default;
        return evaluator.GetQuery(source, specification);
    }
}
