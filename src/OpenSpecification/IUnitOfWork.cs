namespace OpenSpecification;

/// <summary>
/// Commits the changes staged by one or more repositories that share a unit of work, such as an EF Core
/// <c>RepositoryBase&lt;T&gt;</c> over a scoped <c>DbContext</c> whose <c>AutoSaveChanges</c> is <see langword="false"/>.
/// </summary>
/// <remarks>
/// Inject it beside <see cref="IRepositoryBase{T}"/>, or compose both:
/// <c>public interface IRepository&lt;T&gt; : IRepositoryBase&lt;T&gt;, IUnitOfWork where T : class</c>.
/// </remarks>
public interface IUnitOfWork
{
    /// <summary>
    /// Persists the staged changes to the database.
    /// </summary>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while waiting for the task to complete.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the number of state entries written to the database.
    /// </returns>
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
