namespace OpenSpecification;


/// <summary>
/// <para>
/// A <see cref="IRepositoryBase{T}" /> can be used to query and save instances of <typeparamref name="T" />.
/// An <see cref="ISpecification{T}"/> (or derived) is used to encapsulate the LINQ queries against the database.
/// </para>
/// <para>
/// When each write saves is up to the implementation. To commit staged writes, a caller also needs an
/// <see cref="IUnitOfWork"/>, such as a repository that implements both or a composite
/// <c>interface IRepository&lt;T&gt; : IRepositoryBase&lt;T&gt;, IUnitOfWork</c>.
/// </para>
/// </summary>
/// <typeparam name="T">The type of entity being operated on by this repository.</typeparam>
public interface IRepositoryBase<T> : IReadRepositoryBase<T> where T : class
{
    /// <summary>
    /// Adds an entity in the database.
    /// </summary>
    /// <param name="entity">The entity to add.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation.
    /// The task result contains the <typeparamref name="T" />.
    /// </returns>
    Task<T> AddAsync(T entity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds the given entities in the database
    /// </summary>
    /// <param name="entities">The entities to add.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the added entities
    /// (materialized once if <paramref name="entities"/> was a deferred sequence).
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="entities" /> is <see langword="null" />.</exception>
    Task<IEnumerable<T>> AddRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates an entity in the database
    /// </summary>
    /// <param name="entity">The entity to update.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the number of state entries written to the database.</returns>
    /// <remarks>In the EF Core repositories, an entity the context already tracks saves only its changed properties. A detached entity has only its root marked <c>Modified</c>: its navigations and <c>OwnsOne</c> owned entries are neither attached nor saved, and it is updated, never inserted. To save changes to a graph, load it tracked, change it, then update it.</remarks>
    Task<int> UpdateAsync(T entity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Updates the given entities in the database
    /// </summary>
    /// <param name="entities">The entities to update.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the number of state entries written to the database.</returns>
    /// <remarks>In the EF Core repositories, an entity the context already tracks saves only its changed properties. A detached entity has only its root marked <c>Modified</c>: its navigations and <c>OwnsOne</c> owned entries are neither attached nor saved, and it is updated, never inserted. To save changes to a graph, load it tracked, change it, then update it.</remarks>
    Task<int> UpdateRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes an entity in the database
    /// </summary>
    /// <param name="entity">The entity to delete.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the number of state entries written to the database.</returns>
    Task<int> DeleteAsync(T entity, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes the given entities in the database
    /// </summary>
    /// <param name="entities">The entities to remove.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the number of state entries written to the database.</returns>
    Task<int> DeleteRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default);

    /// <summary>
    /// Removes all entities of <typeparamref name="T" /> that match the encapsulated query logic of the
    /// <paramref name="specification"/> from the database.
    /// </summary>
    /// <param name="specification">The encapsulated query logic: an entity specification without a <c>PostProcessingAction</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the number of state entries written to the database.</returns>
    /// <remarks>It loads the matching entities asynchronously, then removes them. <c>ExecuteDeleteAsync</c> deletes them in one statement without loading them.</remarks>
    /// <exception cref="ArgumentNullException">If <paramref name="specification" /> is <see langword="null" />.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> is a projection specification (<see cref="ISpecification{T, TResult}"/>) or defines a <c>PostProcessingAction</c>, before any query runs: only <c>ListAsync</c>, the <c>DbSet</c> extensions <c>ToListAsync</c> and <c>ToEnumerableAsync</c>, and <c>Evaluate</c> apply one (analyzer rule OSPEC004). Use an entity specification (<see cref="ISpecification{T}"/>) and express a filter in <c>Where</c>.</exception>
    Task<int> DeleteRangeAsync(ISpecification<T> specification, CancellationToken cancellationToken = default);

    /// <summary>
    /// Deletes all entities of <typeparamref name="T" /> that match the <paramref name="specification" /> directly in the
    /// data store, without loading them first.
    /// <para>
    /// It evaluates the full specification (including <c>Where</c>, <c>Search</c>, <c>OrderBy</c>, <c>Skip</c> and
    /// <c>Take</c>) and executes at once, whatever the implementation's save policy.
    /// </para>
    /// </summary>
    /// <param name="specification">The encapsulated query logic: an entity specification without a <c>PostProcessingAction</c>.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that represents the asynchronous operation. The task result contains the number of entities deleted.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification" /> is <see langword="null" />.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification" /> is a projection specification (<see cref="ISpecification{T, TResult}" />) or defines a <c>PostProcessingAction</c>.</exception>
    Task<int> ExecuteDeleteAsync(ISpecification<T> specification, CancellationToken cancellationToken = default);
}
