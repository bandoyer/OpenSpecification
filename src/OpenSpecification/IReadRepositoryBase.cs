using OpenSpecification.Paging;

namespace OpenSpecification;

/// <summary>
/// <para>
/// An <see cref="IReadRepositoryBase{T}" /> can be used to query instances of <typeparamref name="T" />.
/// An <see cref="ISpecification{T}"/> (or derived) is used to encapsulate the LINQ queries against the database.
/// </para>
/// </summary>
/// <typeparam name="T">The type of entity being operated on by this repository.</typeparam>
public interface IReadRepositoryBase<T> where T : class
{
    /// <summary>
    /// Finds an entity with the given primary key value.
    /// </summary>
    /// <typeparam name="TId">The type of primary key.</typeparam>
    /// <param name="id">The value of the primary key for the entity to be found.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation.
    /// The task result contains the <typeparamref name="T" />, or <see langword="null"/>.
    /// </returns>
    Task<T?> GetByIdAsync<TId>(TId id, CancellationToken cancellationToken = default) where TId : notnull;

    /// <summary>
    /// Returns the first element of a sequence, or a default value if the sequence contains no elements.
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation.
    /// The task result contains the <typeparamref name="T" />, or <see langword="null"/>.
    /// </returns>
    /// <remarks>It reads the first row in the specification's order, so give it an <c>OrderBy</c> when several rows can match.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Express a filter in <c>Where</c>.</exception>
    Task<T?> FirstOrDefaultAsync(ISpecification<T> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the first element of a sequence, or a default value if the sequence contains no elements.
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation.
    /// The task result contains the <typeparamref name="TResult" />, or the default value.
    /// </returns>
    /// <remarks>It reads the first row in the specification's order, so give it an <c>OrderBy</c> when several rows can match.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004).</exception>
    Task<TResult?> FirstOrDefaultAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the only element of a sequence, or a default value if the sequence is empty; this method throws an exception if there is more than one element in the sequence.
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation.
    /// The task result contains the <typeparamref name="T" />, or <see langword="null"/>.
    /// </returns>
    /// <exception cref="InvalidOperationException">If more than one row matches.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Express a filter in <c>Where</c>.</exception>
    Task<T?> SingleOrDefaultAsync(ISpecification<T> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the only element of a sequence, or a default value if the sequence is empty; this method throws an exception if there is more than one element in the sequence.
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation.
    /// The task result contains the <typeparamref name="TResult" />, or the default value.
    /// </returns>
    /// <exception cref="InvalidOperationException">If more than one row matches.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004).</exception>
    Task<TResult?> SingleOrDefaultAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds all entities of <typeparamref name="T" /> from the database.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation.
    /// The task result contains a <see cref="List{T}" /> that contains elements from the input sequence.
    /// </returns>
    Task<List<T>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds all entities of <typeparamref name="T" />, that matches the encapsulated query logic of the
    /// <paramref name="specification"/>, from the database.
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation.
    /// The task result contains a <see cref="List{T}" /> that contains elements from the input sequence.
    /// </returns>
    /// <remarks>It applies the specification's <c>PostProcessingAction</c>, if any, to the rows the query returns. Of the read methods, only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one; the others throw <see cref="NotSupportedException"/> for such a specification.</remarks>
    Task<List<T>> ListAsync(ISpecification<T> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Finds all entities of <typeparamref name="T" />, that matches the encapsulated query logic of the
    /// <paramref name="specification"/>, from the database.
    /// <para>
    /// Projects each entity into a new form, being <typeparamref name="TResult" />.
    /// </para>
    /// </summary>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation.
    /// The task result contains a <see cref="List{TResult}" /> that contains elements from the input sequence.
    /// </returns>
    /// <remarks>It applies the projection-level <c>PostProcessingAction</c> (<c>Query.Select(...).PostProcessingAction(...)</c>), if any, to the projected rows.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> also defines an entity-level <c>PostProcessingAction</c> (as <c>WithProjectionOf</c> can copy), which a projected query can't run because it never materializes the entities.</exception>
    Task<List<TResult>> ListAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a number that represents how many entities satisfy the encapsulated query logic
    /// of the <paramref name="specification"/>.
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the
    /// number of elements in the input sequence.
    /// </returns>
    /// <remarks>It evaluates the criteria only (<c>Where</c>, <c>Search</c> and entity <c>Distinct()</c>), so <c>Skip</c>, <c>Take</c>, ordering and includes don't change it. A projection specification binds to the <c>CountAsync{TResult}</c> overload, which counts projected results; cast it to <c>ISpecification&lt;T&gt;</c> to ask about its matching entities.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Express a filter in <c>Where</c>.</exception>
    Task<int> CountAsync(ISpecification<T> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the total number of records.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the
    /// number of elements in the input sequence.
    /// </returns>
    Task<int> CountAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns how many projected results the <paramref name="specification"/> yields: the number
    /// <see cref="PagedListAsync{TResult}(ISpecification{T, TResult}, IPagingFilter, CancellationToken)"/> reports as
    /// <see cref="Pagination.TotalItems"/>.
    /// <para>
    /// It evaluates the criteria only, as <see cref="CountAsync(ISpecification{T}, CancellationToken)"/> does, so
    /// <c>Skip</c>, <c>Take</c>, ordering and includes don't change it. It counts one result per entity for a
    /// <c>Select</c>, the flattened results for a <c>SelectMany</c>, the distinct projected results when <c>Distinct()</c>
    /// is enabled, and the surviving groups (after <c>Having</c>) for a <c>GroupBy</c>, or its distinct projected
    /// results with <c>Distinct()</c>. To count the matching entities of a projection specification, cast it:
    /// <c>CountAsync((ISpecification&lt;T&gt;)specification)</c>.
    /// </para>
    /// </summary>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="specification">The encapsulated query logic. It can't have a <c>PostProcessingAction</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the number of projected results.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>.</exception>
    Task<int> CountAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a boolean that represents whether any entity satisfy the encapsulated query logic
    /// of the <paramref name="specification"/> or not.
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains true if the 
    /// source sequence contains any elements; otherwise, false.
    /// </returns>
    /// <remarks>It evaluates the criteria only (<c>Where</c>, <c>Search</c> and entity <c>Distinct()</c>), so <c>Skip</c>, <c>Take</c>, ordering and includes don't change it. A projection specification binds to the <c>AnyAsync{TResult}</c> overload, which checks whether any projected result exists; cast it to <c>ISpecification&lt;T&gt;</c> to ask about its matching entities.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Express a filter in <c>Where</c>.</exception>
    Task<bool> AnyAsync(ISpecification<T> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a boolean whether any entity exists or not.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains true if the 
    /// source sequence contains any elements; otherwise, false.
    /// </returns>
    Task<bool> AnyAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns whether the <paramref name="specification"/> yields any projected result: whether
    /// <see cref="CountAsync{TResult}(ISpecification{T, TResult}, CancellationToken)"/> would be greater than zero.
    /// <para>
    /// It evaluates the criteria only. For a <c>SelectMany</c> it asks whether any flattened result exists, and for a
    /// <c>GroupBy</c> whether any group survives <c>Having</c>.
    /// </para>
    /// </summary>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="specification">The encapsulated query logic. It can't have a <c>PostProcessingAction</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains true if the specification yields
    /// any projected result; otherwise, false.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification"/> is <see langword="null"/>.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>.</exception>
    Task<bool> AnyAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts the entities that match the <paramref name="specification"/>'s criteria, then returns the page of them that
    /// <paramref name="filter"/> asks for, with the page's details. An out-of-range page or page size is clamped to the
    /// pages that exist, as <see cref="Pagination.Create"/> says.
    /// <para>
    /// The count evaluates the criteria only, as CountAsync does. The page applies the rest of the specification too.
    /// </para>
    /// </summary>
    /// <param name="specification">The encapsulated query logic. It can't have Skip, Take, or a PostProcessingAction.</param>
    /// <param name="filter">The page and page size the caller asks for.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the page and its details.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification"/> or <paramref name="filter"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> has Skip or Take.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>.</exception>
    /// <remarks>Give the specification an <c>OrderBy</c>, or rows can move between pages. Leave <c>Skip</c> and <c>Take</c> unset: the <paramref name="filter"/> sets the page (analyzer rule OSPEC003).</remarks>
    Task<PagedResult<T>> PagedListAsync(ISpecification<T> specification, IPagingFilter filter, CancellationToken cancellationToken = default);

    /// <summary>
    /// Counts the projected results the <paramref name="specification"/> yields, as
    /// <see cref="CountAsync{TResult}(ISpecification{T, TResult}, CancellationToken)"/> does, then returns the page of
    /// them that <paramref name="filter"/> asks for, with the page's details. An out-of-range page or page size is
    /// clamped to the pages that exist, as <see cref="Pagination.Create"/> says.
    /// </summary>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="specification">The encapsulated query logic. It can't have Skip, Take, or a PostProcessingAction.</param>
    /// <param name="filter">The page and page size the caller asks for.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the page and its details.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification"/> or <paramref name="filter"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> has Skip or Take.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>.</exception>
    /// <remarks>Give the specification an <c>OrderBy</c>, or rows can move between pages. Leave <c>Skip</c> and <c>Take</c> unset: the <paramref name="filter"/> sets the page (analyzer rule OSPEC003).</remarks>
    Task<PagedResult<TResult>> PagedListAsync<TResult>(ISpecification<T, TResult> specification, IPagingFilter filter, CancellationToken cancellationToken = default);


    /// <summary>
    /// Finds all entities of <typeparamref name="T" />, that matches the encapsulated query logic of the
    /// <paramref name="specification"/>, from the database.
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <returns>
    ///  Returns an IAsyncEnumerable which can be enumerated asynchronously.
    /// </returns>
    /// <remarks>It streams rows as the query reads them and doesn't apply a <c>PostProcessingAction</c>: a specification that defines one throws <see cref="NotSupportedException"/> when this method is called, before enumeration starts.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Express a filter in <c>Where</c>.</exception>
    IAsyncEnumerable<T> AsAsyncEnumerable(ISpecification<T> specification);

    /// <summary>
    /// Finds all entities of <typeparamref name="T" />, that matches the encapsulated query logic of the
    /// <paramref name="specification"/>, from the database.
    /// <para>
    /// Projects each entity into a new form, being <typeparamref name="TResult" />.
    /// </para>
    /// </summary>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <returns>
    ///  Returns an IAsyncEnumerable which can be enumerated asynchronously.
    /// </returns>
    /// <remarks>It streams rows as the query reads them and doesn't apply a <c>PostProcessingAction</c>: a specification that defines one throws <see cref="NotSupportedException"/> when this method is called, before enumeration starts.</remarks>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004).</exception>
    IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<T, TResult> specification);
}
