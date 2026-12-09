using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using OpenSpecification.Paging;

namespace OpenSpecification.Testing;

/// <summary>
/// An <see cref="IRepositoryBase{T}"/> and <see cref="IUnitOfWork"/> that holds its entities in memory and runs real
/// specifications against them through <see cref="InMemorySpecificationEvaluator"/>. Inject it where a handler takes a
/// repository, so a unit test exercises the handler's specifications instead of a mock that never runs them.
/// <para>
/// It follows EF Core's <c>RepositoryBase&lt;T&gt;</c>: <c>PostProcessingAction</c> runs only in <c>ListAsync</c> and
/// every other query throws <see cref="NotSupportedException"/> for it; counts and <c>AnyAsync</c> read the criteria
/// only; <c>PagedListAsync</c> refuses <c>Skip</c> and <c>Take</c>; and with <see cref="AutoSaveChanges"/> off, writes
/// wait for <see cref="SaveChangesAsync"/>. Unlike EF Core, it stores the instances you give it, without copying them,
/// so a change to a stored instance shows at once; it doesn't generate keys, load navigations, or apply query filters,
/// and it isn't thread-safe.
/// </para>
/// </summary>
/// <typeparam name="T">The type of entity being operated on by this repository.</typeparam>
public class InMemoryRepository<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] T>
    : IRepositoryBase<T>, IUnitOfWork where T : class
{
    private readonly InMemorySpecificationEvaluator _evaluator;
    private readonly Func<T, object?>? _keySelector;
    private readonly List<Action<List<T>>> _pendingWrites = [];
    private int _pendingEntries;

    // Saved entities. A commit writes a new list and swaps it in, so a query that is still enumerating never sees a
    // write, and a write that fails leaves the saved entities as they were.
    private List<T> _entities;

    // What queries read: a read-only view, so a PostProcessingAction that changes the list it's given can't change the store.
    private IReadOnlyList<T> Saved => _entities.AsReadOnly();

    /// <summary>
    /// Initializes a repository holding <paramref name="seed"/>.
    /// </summary>
    /// <param name="seed">The entities the repository starts with, already saved. Defaults to none.</param>
    /// <param name="keySelector">
    /// Returns an entity's key, which <see cref="GetByIdAsync{TId}"/> compares with <see cref="object.Equals(object, object)"/>
    /// and which <c>UpdateAsync</c> and <c>DeleteAsync</c> use to find a stored entity that isn't the same instance.
    /// Defaults to the public <c>Id</c> property of <typeparamref name="T"/>, else its <c>&lt;TypeName&gt;Id</c> property
    /// (matched case-insensitively, preferring an exact-case match when both exist).
    /// </param>
    /// <param name="evaluator">The evaluator that runs specifications. Defaults to <see cref="InMemorySpecificationEvaluator.Default"/>.</param>
    public InMemoryRepository(IEnumerable<T>? seed = null, Func<T, object?>? keySelector = null, InMemorySpecificationEvaluator? evaluator = null)
    {
        _entities = seed is null ? [] : ToListOrThrow(seed);
        _keySelector = keySelector ?? ConventionKeySelector;
        _evaluator = evaluator ?? InMemorySpecificationEvaluator.Default;
    }

    /// <summary>
    /// Gets a value indicating whether write methods save at once. Set it to <see langword="false"/> to stage writes until
    /// <see cref="SaveChangesAsync"/>, as an EF Core repository over a shared <c>DbContext</c> does: staged updates and deletes
    /// return 0, and queries don't see staged writes, so a test catches a handler that never saves. The default is <see langword="true"/>.
    /// </summary>
    public bool AutoSaveChanges { get; init; } = true;

    /// <summary>
    /// Gets the default page size and the page size limit that PagedListAsync uses. The default is
    /// <see cref="PaginationSettings.Default"/>.
    /// </summary>
    public PaginationSettings PaginationSettings { get; init; } = PaginationSettings.Default;

    /// <inheritdoc/>
    public virtual async Task<T> AddAsync(T entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        await WriteAsync(1, entities => entities.Add(entity), cancellationToken);
        return entity;
    }

    /// <inheritdoc/>
    public virtual async Task<IEnumerable<T>> AddRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
    {
        var added = ToListOrThrow(entities);
        await WriteAsync(added.Count, saved => saved.AddRange(added), cancellationToken);
        return added;
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">When it saves, if the repository holds neither <paramref name="entity"/> nor an entity with its key.</exception>
    public virtual Task<int> UpdateAsync(T entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return WriteAsync(1, saved => saved[IndexOf(saved, entity, "update")] = entity, cancellationToken);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">When it saves, if the repository holds neither an entity nor an entity with its key.</exception>
    public virtual Task<int> UpdateRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
    {
        var updated = ToListOrThrow(entities);
        return WriteAsync(updated.Count, saved =>
        {
            foreach (var entity in updated)
            {
                saved[IndexOf(saved, entity, "update")] = entity;
            }
        }, cancellationToken);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">When it saves, if the repository holds neither <paramref name="entity"/> nor an entity with its key.</exception>
    public virtual Task<int> DeleteAsync(T entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        return WriteAsync(1, saved => saved.RemoveAt(IndexOf(saved, entity, "delete")), cancellationToken);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">When it saves, if the repository holds neither an entity nor an entity with its key.</exception>
    public virtual Task<int> DeleteRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
    {
        var deleted = ToListOrThrow(entities);
        return WriteAsync(deleted.Count, saved =>
        {
            foreach (var entity in deleted)
            {
                saved.RemoveAt(IndexOf(saved, entity, "delete"));
            }
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public virtual Task<int> DeleteRangeAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(DeleteRangeAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        cancellationToken.ThrowIfCancellationRequested();
        return DeleteRangeAsync(_evaluator.Evaluate(Saved, specification).ToList(), cancellationToken);
    }

    /// <inheritdoc/>
    public virtual Task<int> ExecuteDeleteAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(ExecuteDeleteAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);

        cancellationToken.ThrowIfCancellationRequested();

        // One removal per evaluated entity, so Take(n) removes n entries even when an instance is stored twice.
        var deleted = _evaluator.Evaluate(Saved, specification).ToList();
        Commit([saved =>
        {
            foreach (var entity in deleted)
            {
                saved.RemoveAt(saved.FindIndex(stored => ReferenceEquals(stored, entity)));
            }
        }]);
        return Task.FromResult(deleted.Count);
    }

    /// <summary>
    /// Saves the staged writes, in the order they were made. If one fails, none is saved and all stay staged.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task whose result is the number of entities the staged writes added, updated or deleted.</returns>
    /// <exception cref="InvalidOperationException">If a staged update or delete names an entity the repository doesn't hold.</exception>
    public virtual Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Commit(_pendingWrites);
        var entries = _pendingEntries;
        _pendingWrites.Clear();
        _pendingEntries = 0;
        return Task.FromResult(entries);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">If no key selector was passed and <typeparamref name="T"/> has neither an <c>Id</c> nor a <c>&lt;TypeName&gt;Id</c> property.</exception>
    public virtual Task<T?> GetByIdAsync<TId>(TId id, CancellationToken cancellationToken = default) where TId : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();

        var keySelector = _keySelector ?? throw new InvalidOperationException(
            $"InMemoryRepository<{typeof(T).Name}> can't find an entity by id: {typeof(T).Name} has no public 'Id' or '{typeof(T).Name}Id' property. " +
            "Pass a keySelector to the InMemoryRepository constructor, such as 'entity => entity.Code'.");

        return Task.FromResult(_entities.FirstOrDefault(entity => Equals(keySelector(entity), id)));
    }

    /// <inheritdoc/>
    public virtual Task<T?> FirstOrDefaultAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_evaluator.Evaluate(Saved, specification).FirstOrDefault());
    }

    /// <inheritdoc/>
    public virtual Task<TResult?> FirstOrDefaultAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_evaluator.Evaluate(Saved, specification).FirstOrDefault());
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">If more than one entity matches.</exception>
    public virtual Task<T?> SingleOrDefaultAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_evaluator.Evaluate(Saved, specification).SingleOrDefault());
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">If more than one result matches.</exception>
    public virtual Task<TResult?> SingleOrDefaultAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_evaluator.Evaluate(Saved, specification).SingleOrDefault());
    }

    /// <inheritdoc/>
    public virtual Task<List<T>> ListAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_entities.ToList());
    }

    /// <inheritdoc/>
    public virtual Task<List<T>> ListAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_evaluator.Evaluate(Saved, specification).ToList());
    }

    /// <inheritdoc/>
    public virtual Task<List<TResult>> ListAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        PostProcessingGuard.EnsureEntityActionNotSet(specification, nameof(ListAsync));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_evaluator.Evaluate(Saved, specification).ToList());
    }

    /// <inheritdoc/>
    public virtual Task<int> CountAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_evaluator.EvaluateCriteria(Saved, specification).Count());
    }

    /// <inheritdoc/>
    public virtual Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_entities.Count);
    }

    /// <inheritdoc/>
    public virtual Task<int> CountAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_evaluator.CountProjected(Saved, specification));
    }

    /// <inheritdoc/>
    public virtual Task<bool> AnyAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_evaluator.EvaluateCriteria(Saved, specification).Any());
    }

    /// <inheritdoc/>
    public virtual Task<bool> AnyAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_entities.Count > 0);
    }

    /// <inheritdoc/>
    public virtual Task<bool> AnyAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_evaluator.AnyProjected(Saved, specification));
    }

    /// <inheritdoc/>
    /// <remarks>The default page size and the page size limit are <see cref="PaginationSettings"/>'s.</remarks>
    public virtual Task<PagedResult<T>> PagedListAsync(ISpecification<T> specification, IPagingFilter filter, CancellationToken cancellationToken = default)
    {
        specification.EnsurePageable(filter, PaginationSettings, nameof(PagedListAsync));
        cancellationToken.ThrowIfCancellationRequested();
        var result = _evaluator.GetType() == typeof(InMemorySpecificationEvaluator)
            ? _evaluator.EvaluatePagedCore(Saved, specification, filter, PaginationSettings)
            : _evaluator.EvaluatePaged(Saved, specification, filter, PaginationSettings);
        return Task.FromResult(result);
    }

    /// <inheritdoc/>
    /// <remarks>The default page size and the page size limit are <see cref="PaginationSettings"/>'s.</remarks>
    public virtual Task<PagedResult<TResult>> PagedListAsync<TResult>(ISpecification<T, TResult> specification, IPagingFilter filter, CancellationToken cancellationToken = default)
    {
        specification.EnsurePageable(filter, PaginationSettings, nameof(PagedListAsync));
        cancellationToken.ThrowIfCancellationRequested();
        var result = _evaluator.GetType() == typeof(InMemorySpecificationEvaluator)
            ? _evaluator.EvaluatePagedCore(Saved, specification, filter, PaginationSettings)
            : _evaluator.EvaluatePaged(Saved, specification, filter, PaginationSettings);
        return Task.FromResult(result);
    }

    /// <inheritdoc/>
    public virtual IAsyncEnumerable<T> AsAsyncEnumerable(ISpecification<T> specification)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return _evaluator.Evaluate(Saved, specification).ToAsyncEnumerable();
    }

    /// <inheritdoc/>
    public virtual IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<T, TResult> specification)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return _evaluator.Evaluate(Saved, specification).ToAsyncEnumerable();
    }

    private Task<int> WriteAsync(int entries, Action<List<T>> write, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!AutoSaveChanges)
        {
            _pendingWrites.Add(write);
            _pendingEntries += entries;
            return Task.FromResult(0);
        }

        Commit([write]);
        return Task.FromResult(entries);
    }

    private void Commit(IEnumerable<Action<List<T>>> writes)
    {
        var saved = new List<T>(_entities);
        foreach (var write in writes)
        {
            write(saved);
        }
        _entities = saved;
    }

    private int IndexOf(List<T> saved, T entity, string operation)
    {
        var index = saved.FindIndex(stored => ReferenceEquals(stored, entity));
        if (index < 0 && _keySelector is { } keySelector)
        {
            // A null key identifies nothing, so it never matches another entity's null key.
            if (keySelector(entity) is { } key)
            {
                index = saved.FindIndex(stored => Equals(keySelector(stored), key));
            }
        }

        return index >= 0
            ? index
            : throw new InvalidOperationException(
                $"Can't {operation} the {typeof(T).Name}: the InMemoryRepository holds neither that instance nor one with its key. " +
                "Add it first, or seed the repository with it.");
    }

    private static List<T> ToListOrThrow(IEnumerable<T> entities)
    {
        ArgumentNullException.ThrowIfNull(entities);
        var list = entities.ToList();
        if (list.Contains(null!))
        {
            throw new ArgumentNullException(nameof(entities), "The entities can't contain null.");
        }
        return list;
    }

    private static readonly Func<T, object?>? ConventionKeySelector = FindConventionKey();

    private static Func<T, object?>? FindConventionKey()
    {
        // GetProperties on T keeps to the members [DynamicallyAccessedMembers] preserves.
        var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var typeIdName = typeof(T).Name + "Id";
        var property = Readable(properties, "Id", StringComparison.Ordinal)
            ?? Readable(properties, "Id", StringComparison.OrdinalIgnoreCase)
            ?? Readable(properties, typeIdName, StringComparison.Ordinal)
            ?? Readable(properties, typeIdName, StringComparison.OrdinalIgnoreCase);
        return property is null ? null : entity => property.GetValue(entity);

        // The most derived readable, non-indexed property with that name, so a property that hides an inherited one wins.
        static PropertyInfo? Readable(PropertyInfo[] properties, string name, StringComparison comparison) => properties
            .Where(p => string.Equals(p.Name, name, comparison) && p.CanRead && p.GetIndexParameters().Length == 0)
            .OrderBy(p => Depth(p.DeclaringType))
            .FirstOrDefault();

        static int Depth(Type? declaringType)
        {
            var depth = 0;
            for (var type = typeof(T); type is not null && type != declaringType; type = type.BaseType) depth++;
            return depth;
        }
    }
}
