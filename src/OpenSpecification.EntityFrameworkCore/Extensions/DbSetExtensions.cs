using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore.Query;
using OpenSpecification.Paging;

namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// Runs a specification directly on an EF Core <c>DbSet</c>, without a repository: the same rules as <c>RepositoryBase&lt;T&gt;</c>'s methods of the same names.
/// </summary>
public static class DbSetExtensions
{
    /// <summary>
    /// Applies the <paramref name="specification"/> to <paramref name="source"/> and returns the matching entities, after its <c>PostProcessingAction</c>, if any, as <c>RepositoryBase&lt;T&gt;.ListAsync</c> does.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching entities.</returns>
    public static async Task<List<TSource>> ToListAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        var result = await SpecificationEvaluator.Default.GetQuery(source, specification).ToListAsync(cancellationToken).ConfigureAwait(false);

        return specification.PostProcessingAction is null
            ? result
            : specification.PostProcessingAction(result).AsList();
    }

    /// <summary>
    /// Applies the projection <paramref name="specification"/> to <paramref name="source"/> and returns the projected rows, after its projection-level <c>PostProcessingAction</c>, if any.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic, with its projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The projected rows.</returns>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> also defines an entity-level <c>PostProcessingAction</c> (as <c>WithProjectionOf</c> can copy), which a projected query can't run because it never materializes the entities.</exception>
    public static async Task<List<TResult>> ToListAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureEntityActionNotSet(specification, nameof(ToListAsync));

        var result = await SpecificationEvaluator.Default.GetQuery(source, specification).ToListAsync(cancellationToken).ConfigureAwait(false);

        return specification.PostProcessingAction is null
            ? result
            : specification.PostProcessingAction(result).AsList();
    }

    /// <summary>
    /// Applies the <paramref name="specification"/> to <paramref name="source"/> and returns the matching entities, after its <c>PostProcessingAction</c>, if any.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching entities.</returns>
    public static async Task<IEnumerable<TSource>> ToEnumerableAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        var result = await SpecificationEvaluator.Default.GetQuery(source, specification).ToListAsync(cancellationToken).ConfigureAwait(false);

        return specification.PostProcessingAction is null
            ? result
            : specification.PostProcessingAction(result);
    }

    /// <summary>
    /// Applies the projection <paramref name="specification"/> to <paramref name="source"/> and returns the projected rows, after its projection-level <c>PostProcessingAction</c>, if any.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic, with its projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The projected rows.</returns>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> also defines an entity-level <c>PostProcessingAction</c> (as <c>WithProjectionOf</c> can copy), which a projected query can't run because it never materializes the entities.</exception>
    public static async Task<IEnumerable<TResult>> ToEnumerableAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureEntityActionNotSet(specification, nameof(ToEnumerableAsync));

        var result = await SpecificationEvaluator.Default.GetQuery(source, specification).ToListAsync(cancellationToken).ConfigureAwait(false);

        return specification.PostProcessingAction is null
            ? result
            : specification.PostProcessingAction(result);
    }

    /// <summary>
    /// Returns the first entity the <paramref name="specification"/> selects from <paramref name="source"/>, or <see langword="null"/>.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The first matching entity, or <see langword="null"/>.</returns>
    /// <remarks>It reads the first row in the specification's order, so give it an <c>OrderBy</c> when several rows can match.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Express a filter in <c>Where</c>.</exception>
    public static async Task<TSource?> FirstOrDefaultAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the first projected row the <paramref name="specification"/> selects from <paramref name="source"/>, or the default value.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic, with its projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The first projected row, or the default value.</returns>
    /// <remarks>It reads the first row in the specification's order, so give it an <c>OrderBy</c> when several rows can match.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004).</exception>
    public static async Task<TResult?> FirstOrDefaultAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the only entity the <paramref name="specification"/> selects from <paramref name="source"/>, or <see langword="null"/>.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The matching entity, or <see langword="null"/>.</returns>
    /// <exception cref="InvalidOperationException">If more than one row matches.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Express a filter in <c>Where</c>.</exception>
    public static async Task<TSource?> SingleOrDefaultAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the only projected row the <paramref name="specification"/> selects from <paramref name="source"/>, or the default value.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic, with its projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The projected row, or the default value.</returns>
    /// <exception cref="InvalidOperationException">If more than one row matches.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004).</exception>
    public static async Task<TResult?> SingleOrDefaultAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns how many entities in <paramref name="source"/> match the <paramref name="specification"/>'s criteria.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of matching entities.</returns>
    /// <remarks>It evaluates the criteria only (<c>Where</c>, <c>Search</c> and entity <c>Distinct()</c>), so <c>Skip</c>, <c>Take</c>, ordering and includes don't change it. A projection specification binds to the <c>CountAsync{TSource, TResult}</c> overload, which counts projected results; cast it to <c>ISpecification&lt;TSource&gt;</c> to ask about its matching entities.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Express a filter in <c>Where</c>.</exception>
    public static async Task<int> CountAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly).CountAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns whether any entity in <paramref name="source"/> matches the <paramref name="specification"/>'s criteria.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> if any entity matches.</returns>
    /// <remarks>It evaluates the criteria only (<c>Where</c>, <c>Search</c> and entity <c>Distinct()</c>), so <c>Skip</c>, <c>Take</c>, ordering and includes don't change it. A projection specification binds to the <c>AnyAsync{TSource, TResult}</c> overload, which checks whether any projected result exists; cast it to <c>ISpecification&lt;TSource&gt;</c> to ask about its matching entities.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Express a filter in <c>Where</c>.</exception>
    public static async Task<bool> AnyAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
        return await SpecificationEvaluator.Default.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly).AnyAsync(cancellationToken).ConfigureAwait(false);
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
    public static async Task<int> CountAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
        return await PagedQuery.CountAsync(SpecificationEvaluator.Default.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly), specification, cancellationToken).ConfigureAwait(false);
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
    public static async Task<bool> AnyAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource, TResult>(
      this DbSet<TSource> source,
      ISpecification<TSource, TResult> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
        return await PagedQuery.AnyAsync(SpecificationEvaluator.Default.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly), specification, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Streams the entities the <paramref name="specification"/> selects from <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <returns>The matching entities, read as they are enumerated.</returns>
    /// <remarks>It streams rows as the query reads them and doesn't apply a <c>PostProcessingAction</c>: a specification that defines one throws <see cref="NotSupportedException"/> when this method is called, before enumeration starts.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Express a filter in <c>Where</c>.</exception>
    public static IAsyncEnumerable<TSource> AsAsyncEnumerable<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return SpecificationEvaluator.Default.GetQuery(source, specification).AsAsyncEnumerable();
    }

    /// <summary>
    /// Streams the projected rows the <paramref name="specification"/> selects from <paramref name="source"/>.
    /// </summary>
    /// <param name="source">The <c>DbSet</c> to query.</param>
    /// <param name="specification">The encapsulated query logic, with its projection.</param>
    /// <returns>The projected rows, read as they are enumerated.</returns>
    /// <remarks>It streams rows as the query reads them and doesn't apply a <c>PostProcessingAction</c>: a specification that defines one throws <see cref="NotSupportedException"/> when this method is called, before enumeration starts.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004).</exception>
    public static IAsyncEnumerable<TResult> AsAsyncEnumerable<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource, TResult>(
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
    public static Task<PagedResult<TSource>> ToPagedListAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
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
    public static async Task<PagedResult<TSource>> ToPagedListAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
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
        return await PagedQuery.ToPagedResultAsync(evaluator.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly), evaluator.GetQuery(source, specification), filter, settings, cancellationToken).ConfigureAwait(false);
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
    public static Task<PagedResult<TResult>> ToPagedListAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource, TResult>(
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
    public static async Task<PagedResult<TResult>> ToPagedListAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource, TResult>(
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
        return await PagedQuery.ToPagedResultAsync(evaluator.GetQuery(source, specification, SpecificationEvaluationStage.CriteriaOnly), evaluator.GetQuery(source, specification), specification, filter, settings, cancellationToken).ConfigureAwait(false);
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
    public static async Task<int> ExecuteDeleteAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
      this DbSet<TSource> source,
      ISpecification<TSource> specification,
      CancellationToken cancellationToken = default)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(ExecuteDeleteAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        return await SpecificationEvaluator.Default.GetQuery(source, specification).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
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
    public static async Task<int> ExecuteUpdateAsync<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TSource>(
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
        return await SpecificationEvaluator.Default.GetQuery(source, specification).ExecuteUpdateAsync(setPropertyCalls, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Applies the <paramref name="specification"/> to <paramref name="source"/> and returns the query, without running it.
    /// </summary>
    /// <param name="source">The query to extend.</param>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="evaluator">The evaluator to apply it with; <c>SpecificationEvaluator.Default</c> when <see langword="null"/>.</param>
    /// <returns>The query with the specification applied.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/> or <paramref name="specification"/> is <see langword="null"/>.</exception>
    /// <remarks>It returns the query for EF Core operators of your own. It ignores <c>PostProcessingAction</c>, which runs only on materialized rows: call <c>ToListAsync(specification)</c> for it.</remarks>
    public static IQueryable<TSource> WithSpecification<TSource>(
      this IQueryable<TSource> source,
      ISpecification<TSource> specification,
      ISpecificationEvaluator? evaluator = null)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        evaluator ??= SpecificationEvaluator.Default;
        return evaluator.GetQuery(source, specification);
    }

    /// <summary>
    /// Applies the projection <paramref name="specification"/> to <paramref name="source"/> and returns the projected query, without running it.
    /// </summary>
    /// <param name="source">The query to extend.</param>
    /// <param name="specification">The encapsulated query logic, with its projection.</param>
    /// <param name="evaluator">The evaluator to apply it with; <c>SpecificationEvaluator.Default</c> when <see langword="null"/>.</param>
    /// <returns>The projected query.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="source"/> or <paramref name="specification"/> is <see langword="null"/>.</exception>
    /// <remarks>It returns the query for EF Core operators of your own. It ignores <c>PostProcessingAction</c>, which runs only on materialized rows: call <c>ToListAsync(specification)</c> for it.</remarks>
    public static IQueryable<TResult> WithSpecification<TSource, TResult>(
      this IQueryable<TSource> source,
      ISpecification<TSource, TResult> specification,
      ISpecificationEvaluator? evaluator = null)
      where TSource : class
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(specification);
        evaluator ??= SpecificationEvaluator.Default;
        return evaluator.GetQuery(source, specification);
    }
}
