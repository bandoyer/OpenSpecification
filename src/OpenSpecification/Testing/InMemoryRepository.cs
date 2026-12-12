using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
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
    private readonly List<PendingWrite> _pendingWrites = [];

    // Replace the collection on success so existing queries keep their snapshot of the saved instances.
    private ReadOnlyCollection<T> _saved;

    /// <summary>
    /// Initializes a repository holding <paramref name="seed"/>.
    /// </summary>
    /// <param name="seed">The initial saved entities. Each object instance may appear only once.</param>
    /// <param name="keySelector">
    /// Returns an entity's key, which <see cref="GetByIdAsync{TId}"/> compares with <see cref="object.Equals(object, object)"/>
    /// and which <c>UpdateAsync</c> and <c>DeleteAsync</c> use to find a stored entity that isn't the same instance.
    /// Defaults to the public <c>Id</c> property of <typeparamref name="T"/>, else its <c>&lt;TypeName&gt;Id</c> property
    /// (matched case-insensitively, preferring an exact-case match when both exist).
    /// </param>
    /// <param name="evaluator">The evaluator that runs specifications. Defaults to <see cref="InMemorySpecificationEvaluator.Default"/>.</param>
    /// <exception cref="ArgumentException">The seed contains the same object instance more than once.</exception>
    public InMemoryRepository(IEnumerable<T>? seed = null, Func<T, object?>? keySelector = null, InMemorySpecificationEvaluator? evaluator = null)
    {
        var initial = seed is null ? [] : ToListOrThrow(seed, nameof(seed));
        if (new HashSet<T>(initial, ReferenceEqualityComparer.Instance).Count != initial.Count)
        {
            throw new ArgumentException("The seed must contain distinct object instances.", nameof(seed));
        }

        _saved = initial.AsReadOnly();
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
    /// <exception cref="InvalidOperationException">When saving an instance the repository already holds.</exception>
    public virtual Task<T> AddAsync(T entity, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(entity);
            _ = WriteRange(PendingWriteKind.Add, [entity], cancellationToken);
            return Task.FromResult(entity);
        }
        catch (Exception ex)
        {
            return FromException<T>(ex);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">When saving an instance the repository already holds.</exception>
    public virtual Task<IEnumerable<T>> AddRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
    {
        try
        {
            var added = ToListOrThrow(entities, nameof(entities));
            _ = WriteRange(PendingWriteKind.Add, added, cancellationToken);
            return Task.FromResult<IEnumerable<T>>(added);
        }
        catch (Exception ex)
        {
            return FromException<IEnumerable<T>>(ex);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">When it saves, if the repository holds neither <paramref name="entity"/> nor an entity with its key.</exception>
    public virtual Task<int> UpdateAsync(T entity, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(entity);
            return Task.FromResult(WriteRange(PendingWriteKind.Update, [entity], cancellationToken));
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">When it saves, if the repository holds neither an entity nor an entity with its key.</exception>
    public virtual Task<int> UpdateRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
    {
        try
        {
            var updated = ToListOrThrow(entities, nameof(entities));
            return Task.FromResult(WriteRange(PendingWriteKind.Update, updated, cancellationToken));
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">When it saves, if the repository holds neither <paramref name="entity"/> nor an entity with its key.</exception>
    public virtual Task<int> DeleteAsync(T entity, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(entity);
            return Task.FromResult(WriteRange(PendingWriteKind.Delete, [entity], cancellationToken));
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">When it saves, if the repository holds neither an entity nor an entity with its key.</exception>
    public virtual Task<int> DeleteRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
    {
        try
        {
            var deleted = ToListOrThrow(entities, nameof(entities));
            return Task.FromResult(WriteRange(PendingWriteKind.Delete, deleted, cancellationToken));
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<int> DeleteRangeAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            var matched = EvaluateForDelete(specification, nameof(DeleteRangeAsync), cancellationToken);
            return DeleteRangeAsync(matched, cancellationToken);
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<int> ExecuteDeleteAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            var matched = EvaluateForDelete(specification, nameof(ExecuteDeleteAsync), cancellationToken);
            var deleted = new HashSet<T>(matched, ReferenceEqualityComparer.Instance);
            cancellationToken.ThrowIfCancellationRequested();
            if (deleted.Count == 0) return Task.FromResult(0);

            var remaining = _saved.Where(entity => !deleted.Contains(entity)).ToList();
            if (_saved.Count - remaining.Count != deleted.Count) throw MissingEntityException("delete");

            _saved = remaining.AsReadOnly();
            return Task.FromResult(deleted.Count);
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
    }

    private IEnumerable<T> EvaluateForDelete(ISpecification<T> specification, string operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, operation);
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        cancellationToken.ThrowIfCancellationRequested();
        return _evaluator.Evaluate(_saved, specification);
    }

    /// <summary>
    /// Saves the staged writes, in the order they were made. If one fails, none is saved and all stay staged.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task whose result is the number of entities the staged writes added, updated or deleted.</returns>
    /// <exception cref="InvalidOperationException">If a staged update or delete names an entity the repository doesn't hold.</exception>
    public virtual Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entries = Commit(_pendingWrites);
            _pendingWrites.Clear();
            return Task.FromResult(entries);
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">If no key selector was passed and <typeparamref name="T"/> has neither an <c>Id</c> nor a <c>&lt;TypeName&gt;Id</c> property.</exception>
    public virtual Task<T?> GetByIdAsync<TId>(TId id, CancellationToken cancellationToken = default) where TId : notnull
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var keySelector = _keySelector ?? throw new InvalidOperationException(
                $"InMemoryRepository<{typeof(T).Name}> can't find an entity by id: {typeof(T).Name} has no public 'Id' or '{ConventionTypeName}Id' property. " +
                "Pass a keySelector to the InMemoryRepository constructor, such as 'entity => entity.Code'.");

            if (id is null)
            {
                return Task.FromResult<T?>(null);
            }

            for (var i = 0; i < _saved.Count; i++)
            {
                var entity = _saved[i];
                if (Equals(keySelector(entity), id))
                {
                    return Task.FromResult<T?>(entity);
                }
            }

            return Task.FromResult<T?>(null);
        }
        catch (Exception ex)
        {
            return FromException<T?>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<T?> FirstOrDefaultAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_evaluator.Evaluate(_saved, specification).FirstOrDefault());
        }
        catch (Exception ex)
        {
            return FromException<T?>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<TResult?> FirstOrDefaultAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_evaluator.Evaluate(_saved, specification).FirstOrDefault());
        }
        catch (Exception ex)
        {
            return FromException<TResult?>(ex);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">If more than one entity matches.</exception>
    public virtual Task<T?> SingleOrDefaultAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_evaluator.Evaluate(_saved, specification).SingleOrDefault());
        }
        catch (Exception ex)
        {
            return FromException<T?>(ex);
        }
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">If more than one result matches.</exception>
    public virtual Task<TResult?> SingleOrDefaultAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_evaluator.Evaluate(_saved, specification).SingleOrDefault());
        }
        catch (Exception ex)
        {
            return FromException<TResult?>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<List<T>> ListAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new List<T>(_saved));
        }
        catch (Exception ex)
        {
            return FromException<List<T>>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<List<T>> ListAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(specification);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_evaluator.Evaluate(_saved, specification).ToList());
        }
        catch (Exception ex)
        {
            return FromException<List<T>>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<List<TResult>> ListAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            PostProcessingGuard.EnsureEntityActionNotSet(specification, nameof(ListAsync));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_evaluator.Evaluate(_saved, specification).ToList());
        }
        catch (Exception ex)
        {
            return FromException<List<TResult>>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<int> CountAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_evaluator.EvaluateCriteria(_saved, specification).Count());
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_saved.Count);
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<int> CountAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_evaluator.CountProjected(_saved, specification));
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<bool> AnyAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_evaluator.EvaluateCriteria(_saved, specification).Any());
        }
        catch (Exception ex)
        {
            return FromException<bool>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<bool> AnyAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_saved.Count > 0);
        }
        catch (Exception ex)
        {
            return FromException<bool>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual Task<bool> AnyAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        try
        {
            PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(_evaluator.AnyProjected(_saved, specification));
        }
        catch (Exception ex)
        {
            return FromException<bool>(ex);
        }
    }

    /// <inheritdoc/>
    /// <remarks>The default page size and the page size limit are <see cref="PaginationSettings"/>'s.</remarks>
    public virtual Task<PagedResult<T>> PagedListAsync(ISpecification<T> specification, IPagingFilter filter, CancellationToken cancellationToken = default)
    {
        try
        {
            specification.EnsurePageable(filter, PaginationSettings, nameof(PagedListAsync));
            cancellationToken.ThrowIfCancellationRequested();
            var result = _evaluator.GetType() == typeof(InMemorySpecificationEvaluator)
                ? _evaluator.EvaluatePagedCore(_saved, specification, filter, PaginationSettings)
                : _evaluator.EvaluatePaged(_saved, specification, filter, PaginationSettings);
            return Task.FromResult(result);
        }
        catch (Exception ex)
        {
            return FromException<PagedResult<T>>(ex);
        }
    }

    /// <inheritdoc/>
    /// <remarks>The default page size and the page size limit are <see cref="PaginationSettings"/>'s.</remarks>
    public virtual Task<PagedResult<TResult>> PagedListAsync<TResult>(ISpecification<T, TResult> specification, IPagingFilter filter, CancellationToken cancellationToken = default)
    {
        try
        {
            specification.EnsurePageable(filter, PaginationSettings, nameof(PagedListAsync));
            cancellationToken.ThrowIfCancellationRequested();
            var result = _evaluator.GetType() == typeof(InMemorySpecificationEvaluator)
                ? _evaluator.EvaluatePagedCore(_saved, specification, filter, PaginationSettings)
                : _evaluator.EvaluatePaged(_saved, specification, filter, PaginationSettings);
            return Task.FromResult(result);
        }
        catch (Exception ex)
        {
            return FromException<PagedResult<TResult>>(ex);
        }
    }

    /// <inheritdoc/>
    public virtual IAsyncEnumerable<T> AsAsyncEnumerable(ISpecification<T> specification)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return new CancellableAsyncEnumerable<T>(_evaluator.Evaluate(_saved, specification));
    }

    /// <inheritdoc/>
    public virtual IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<T, TResult> specification)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return new CancellableAsyncEnumerable<TResult>(_evaluator.Evaluate(_saved, specification));
    }

    private int WriteRange(PendingWriteKind kind, IReadOnlyList<T> entities, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (entities.Count == 0) return 0;

        // A bulk delete can remove a staged target before SaveChangesAsync. Never retarget that
        // write to an unrelated instance with the same key. Detached inputs can still match by key.
        var bindStored = !AutoSaveChanges && kind != PendingWriteKind.Add;
        var stored = bindStored && entities.Count > 1 ? new HashSet<T>(_saved, ReferenceEqualityComparer.Instance) : null;
        var batch = AutoSaveChanges ? new List<PendingWrite>(entities.Count) : _pendingWrites;
        foreach (var entity in entities)
        {
            var byReference = bindStored && (stored?.Contains(entity) ?? _saved.Contains(entity, ReferenceEqualityComparer.Instance));
            batch.Add(new PendingWrite(kind, entity, byReference));
        }

        return AutoSaveChanges ? Commit(batch) : 0;
    }

    private int Commit(List<PendingWrite> writes)
    {
        if (writes.Count == 0) return 0;

        // Keep changes local until the entire batch succeeds. Both the original instance and
        // its replacement refer to the same change, so repeated writes count only once.
        var changes = new List<Change>(_saved.Count + writes.Count);
        var byInstance = new Dictionary<T, Change>(_saved.Count, ReferenceEqualityComparer.Instance);
        foreach (var entity in _saved)
        {
            var change = new Change(entity, ChangeState.Unchanged);
            byInstance.Add(entity, change);
            changes.Add(change);
        }

        foreach (var write in writes)
        {
            var entity = write.Entity;
            byInstance.TryGetValue(entity, out var change);
            if (write.Kind == PendingWriteKind.Add)
            {
                if (change is { State: not (ChangeState.Deleted or ChangeState.Canceled) } && ReferenceEquals(change.Entity, entity))
                {
                    if (change.State == ChangeState.Added) continue;
                    throw new InvalidOperationException("The repository already holds this instance. Use UpdateAsync to change it.");
                }

                var added = new Change(entity, ChangeState.Added);
                byInstance[entity] = added;
                changes.Add(added);
                continue;
            }

            if (change is null && !write.ByReference && _keySelector?.Invoke(entity) is { } key)
            {
                change = FindByKey(changes, _keySelector, key);
            }

            if (change is null or { State: ChangeState.Canceled })
            {
                throw MissingEntityException(write.Kind == PendingWriteKind.Update ? "update" : "delete");
            }

            if (change.State == ChangeState.Deleted) continue;

            if (write.Kind == PendingWriteKind.Delete)
            {
                change.State = change.State == ChangeState.Added ? ChangeState.Canceled : ChangeState.Deleted;
            }
            else
            {
                change.Entity = entity;
                byInstance[entity] = change;
                if (change.State == ChangeState.Unchanged) change.State = ChangeState.Modified;
            }
        }

        var saved = new List<T>(changes.Count);
        var affected = 0;
        foreach (var change in changes)
        {
            if (change.State == ChangeState.Canceled) continue;
            if (change.State != ChangeState.Deleted) saved.Add(change.Entity);
            if (change.State != ChangeState.Unchanged) affected++;
        }

        _saved = saved.AsReadOnly();
        return affected;
    }

    private static Change? FindByKey(List<Change> changes, Func<T, object?> keySelector, object key)
    {
        Change? deleted = null;
        foreach (var change in changes)
        {
            if (change.State == ChangeState.Canceled || !Equals(keySelector(change.Entity), key)) continue;
            if (change.State != ChangeState.Deleted) return change;
            deleted = change;
        }

        return deleted;
    }

    private static InvalidOperationException MissingEntityException(string operation) => new(
        $"Can't {operation} the {typeof(T).Name}: the InMemoryRepository holds neither that instance nor one with its key. " +
        "Add it first, or seed the repository with it.");

    private static Task<TResult> FromException<TResult>(Exception ex)
    {
        var builder = AsyncTaskMethodBuilder<TResult>.Create();
        builder.SetException(ex);
        return builder.Task;
    }

    private static List<T> ToListOrThrow(IEnumerable<T> entities, string paramName)
    {
        ArgumentNullException.ThrowIfNull(entities, paramName);
        var list = entities.ToList();
        if (list.Contains(null!))
        {
            throw new ArgumentNullException(paramName, $"The {paramName} can't contain null.");
        }
        return list;
    }

    private static readonly string ConventionTypeName = GetConventionTypeName();
    private static readonly Func<T, object?>? ConventionKeySelector = FindConventionKey();

    private static string GetConventionTypeName()
    {
        var name = typeof(T).Name;
        var backtick = name.IndexOf('`');
        return backtick >= 0 ? name[..backtick] : name;
    }

    private static Func<T, object?>? FindConventionKey()
    {
        // GetProperties on T keeps to the members [DynamicallyAccessedMembers] preserves.
        var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);
        var typeIdName = ConventionTypeName + "Id";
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

    private enum PendingWriteKind { Add, Update, Delete }

    private readonly record struct PendingWrite(PendingWriteKind Kind, T Entity, bool ByReference);

    private enum ChangeState { Unchanged, Added, Modified, Deleted, Canceled }

    private sealed class Change(T entity, ChangeState state)
    {
        public T Entity = entity;
        public ChangeState State = state;
    }

    private sealed class CancellableAsyncEnumerable<TItem>(IEnumerable<TItem> source) : IAsyncEnumerable<TItem>
    {
        public IAsyncEnumerator<TItem> GetAsyncEnumerator(CancellationToken cancellationToken = default)
            => new Enumerator(source, cancellationToken);

        private sealed class Enumerator(IEnumerable<TItem> source, CancellationToken cancellationToken) : IAsyncEnumerator<TItem>
        {
            private IEnumerator<TItem>? _enumerator;
            private bool _disposed;

            public TItem Current => _enumerator is null ? default! : _enumerator.Current;

            public ValueTask<bool> MoveNextAsync()
            {
                if (_disposed)
                {
                    return ValueTask.FromResult(false);
                }

                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    _enumerator ??= source.GetEnumerator();
                    return ValueTask.FromResult(_enumerator.MoveNext());
                }
                catch (Exception ex)
                {
                    return new ValueTask<bool>(FromException<bool>(ex));
                }
            }

            public ValueTask DisposeAsync()
            {
                _disposed = true;
                var enumerator = _enumerator;
                _enumerator = null;
                if (enumerator is not null)
                {
                    try
                    {
                        enumerator.Dispose();
                    }
                    catch (Exception ex)
                    {
                        return ValueTask.FromException(ex);
                    }
                }

                return ValueTask.CompletedTask;
            }
        }
    }
}
