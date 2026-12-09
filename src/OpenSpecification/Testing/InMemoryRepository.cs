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
        _entities = seed is null ? [] : ToListOrThrow(seed, nameof(seed));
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
    public virtual Task<T> AddAsync(T entity, CancellationToken cancellationToken = default)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(entity);
            _ = Write(PendingWriteKind.Add, entity, cancellationToken);
            return Task.FromResult(entity);
        }
        catch (Exception ex)
        {
            return FromException<T>(ex);
        }
    }

    /// <inheritdoc/>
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
            return Task.FromResult(Write(PendingWriteKind.Update, entity, cancellationToken));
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
            return Task.FromResult(Write(PendingWriteKind.Delete, entity, cancellationToken));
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
            ArgumentNullException.ThrowIfNull(specification);
            PostProcessingGuard.EnsureNotSet(specification, nameof(DeleteRangeAsync));
            BulkSpecificationGuard.EnsureEntitySpecification(specification);
            cancellationToken.ThrowIfCancellationRequested();
            return DeleteRangeAsync(_evaluator.Evaluate(Saved, specification).ToList(), cancellationToken);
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
            ArgumentNullException.ThrowIfNull(specification);
            PostProcessingGuard.EnsureNotSet(specification, nameof(ExecuteDeleteAsync));
            BulkSpecificationGuard.EnsureEntitySpecification(specification);
            cancellationToken.ThrowIfCancellationRequested();

            // One removal per evaluated entity, so Take(n) removes n entries even when an instance is stored twice.
            var deleted = _evaluator.Evaluate(Saved, specification).ToList();
            if (deleted.Count > 0)
            {
                var saved = new List<T>(_entities);
                foreach (var entity in deleted)
                {
                    saved.RemoveAt(saved.FindIndex(stored => ReferenceEquals(stored, entity)));
                }
                _entities = saved;
            }

            return Task.FromResult(deleted.Count);
        }
        catch (Exception ex)
        {
            return FromException<int>(ex);
        }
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

            return Task.FromResult(_entities.FirstOrDefault(entity => Equals(keySelector(entity), id)));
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
            return Task.FromResult(_evaluator.Evaluate(Saved, specification).FirstOrDefault());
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
            return Task.FromResult(_evaluator.Evaluate(Saved, specification).FirstOrDefault());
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
            return Task.FromResult(_evaluator.Evaluate(Saved, specification).SingleOrDefault());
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
            return Task.FromResult(_evaluator.Evaluate(Saved, specification).SingleOrDefault());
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
            return Task.FromResult(_entities.ToList());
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
            return Task.FromResult(_evaluator.Evaluate(Saved, specification).ToList());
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
            return Task.FromResult(_evaluator.Evaluate(Saved, specification).ToList());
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
            return Task.FromResult(_evaluator.EvaluateCriteria(Saved, specification).Count());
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
            return Task.FromResult(_entities.Count);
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
            return Task.FromResult(_evaluator.CountProjected(Saved, specification));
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
            return Task.FromResult(_evaluator.EvaluateCriteria(Saved, specification).Any());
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
            return Task.FromResult(_entities.Count > 0);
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
            return Task.FromResult(_evaluator.AnyProjected(Saved, specification));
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
                ? _evaluator.EvaluatePagedCore(Saved, specification, filter, PaginationSettings)
                : _evaluator.EvaluatePaged(Saved, specification, filter, PaginationSettings);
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
                ? _evaluator.EvaluatePagedCore(Saved, specification, filter, PaginationSettings)
                : _evaluator.EvaluatePaged(Saved, specification, filter, PaginationSettings);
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
        return new CancellableAsyncEnumerable<T>(_evaluator.Evaluate(Saved, specification));
    }

    /// <inheritdoc/>
    public virtual IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<T, TResult> specification)
    {
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return new CancellableAsyncEnumerable<TResult>(_evaluator.Evaluate(Saved, specification));
    }

    private int Write(PendingWriteKind kind, T entity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var bound = !AutoSaveChanges && kind != PendingWriteKind.Add && ContainsReference(_entities, entity);
        var write = new PendingWrite(kind, entity, bound, 0);

        if (!AutoSaveChanges)
        {
            _pendingWrites.Add(write);
            return 0;
        }

        return Commit([write]);
    }

    private int WriteRange(PendingWriteKind kind, List<T> entities, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (entities.Count == 0)
        {
            return 0;
        }

        HashSet<T>? storedRefs = null;
        if (!AutoSaveChanges && kind != PendingWriteKind.Add && entities.Count > 1 && _entities.Count > 0)
        {
            storedRefs = new HashSet<T>(_entities, ReferenceEqualityComparer.Instance);
        }

        Dictionary<T, int>? deleteOccurrences = null;
        if (kind == PendingWriteKind.Delete && entities.Count > 1)
        {
            deleteOccurrences = new Dictionary<T, int>(entities.Count, ReferenceEqualityComparer.Instance);
        }

        if (!AutoSaveChanges)
        {
            for (var i = 0; i < entities.Count; i++)
            {
                var entity = entities[i];
                var bound = kind != PendingWriteKind.Add
                    && (storedRefs is not null ? storedRefs.Contains(entity) : ContainsReference(_entities, entity));
                var occurrence = NextOccurrence(deleteOccurrences, entity);
                _pendingWrites.Add(new PendingWrite(kind, entity, bound, occurrence));
            }
            return 0;
        }

        var batch = new List<PendingWrite>(entities.Count);
        for (var i = 0; i < entities.Count; i++)
        {
            var entity = entities[i];
            var occurrence = NextOccurrence(deleteOccurrences, entity);
            batch.Add(new PendingWrite(kind, entity, false, occurrence));
        }

        return Commit(batch);
    }

    private static int NextOccurrence(Dictionary<T, int>? occurrences, T entity)
    {
        if (occurrences is null)
        {
            return 0;
        }

        if (occurrences.TryGetValue(entity, out var count))
        {
            occurrences[entity] = count + 1;
            return count;
        }

        occurrences[entity] = 1;
        return 0;
    }

    private static bool ContainsReference(List<T> entities, T entity)
    {
        for (var i = 0; i < entities.Count; i++)
        {
            if (ReferenceEquals(entities[i], entity))
            {
                return true;
            }
        }

        return false;
    }

    private int Commit(IReadOnlyList<PendingWrite> writes)
    {
        if (writes.Count == 0)
        {
            return 0;
        }

        var slots = new List<CommitSlot>(_entities.Count + writes.Count);
        for (var i = 0; i < _entities.Count; i++)
        {
            slots.Add(new CommitSlot(_entities[i], SlotState.Unchanged));
        }

        HashSet<T>? addedRefs = null;
        HashSet<T>? cancelledAdds = null;

        for (var i = 0; i < writes.Count; i++)
        {
            var write = writes[i];
            switch (write.Kind)
            {
                case PendingWriteKind.Add:
                    addedRefs ??= new HashSet<T>(ReferenceEqualityComparer.Instance);
                    if (addedRefs.Add(write.Entity))
                    {
                        cancelledAdds?.Remove(write.Entity);
                        slots.Add(new CommitSlot(write.Entity, SlotState.Added));
                    }
                    break;

                case PendingWriteKind.Update:
                {
                    var allowKeyFallback = !write.BoundToStoredInstance
                        && (cancelledAdds is null || !cancelledAdds.Contains(write.Entity));
                    var index = FindSlotIndexForUpdate(slots, write.Entity, allowKeyFallback);
                    var slot = slots[index];
                    if (slot.State != SlotState.Deleted)
                    {
                        if (slot.State == SlotState.Added && !ReferenceEquals(slot.Entity, write.Entity))
                        {
                            addedRefs?.Remove(slot.Entity);
                            addedRefs?.Add(write.Entity);
                        }

                        slot.Entity = write.Entity;
                        if (slot.State == SlotState.Unchanged)
                        {
                            slot.State = SlotState.Modified;
                        }
                        slots[index] = slot;
                    }
                    break;
                }

                case PendingWriteKind.Delete:
                {
                    var allowKeyFallback = !write.BoundToStoredInstance
                        && (cancelledAdds is null || !cancelledAdds.Contains(write.Entity));
                    var index = FindSlotIndexForDelete(slots, write.Entity, write.Occurrence, allowKeyFallback);
                    var slot = slots[index];
                    if (slot.State == SlotState.Added)
                    {
                        addedRefs?.Remove(slot.Entity);
                        cancelledAdds ??= new HashSet<T>(ReferenceEqualityComparer.Instance);
                        cancelledAdds.Add(slot.Entity);
                        cancelledAdds.Add(slot.OriginalEntity);
                        cancelledAdds.Add(write.Entity);
                        slots.RemoveAt(index);
                    }
                    else if (slot.State != SlotState.Deleted)
                    {
                        slot.State = SlotState.Deleted;
                        slots[index] = slot;
                    }
                    break;
                }
            }
        }

        var saved = new List<T>(slots.Count);
        var affected = 0;
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (slot.State != SlotState.Unchanged)
            {
                affected++;
            }

            if (slot.State != SlotState.Deleted)
            {
                saved.Add(slot.Entity);
            }
        }

        _entities = saved;
        return affected;
    }

    private int FindSlotIndexForUpdate(List<CommitSlot> slots, T entity, bool allowKeyFallback)
    {
        var index = FindByReference(slots, entity, deleted: false);
        if (index < 0)
        {
            index = FindByReference(slots, entity, deleted: true);
        }

        if (index < 0 && allowKeyFallback && _keySelector is { } keySelector && keySelector(entity) is { } key)
        {
            index = FindByKey(slots, keySelector, key, deleted: false);
            if (index < 0)
            {
                index = FindByKey(slots, keySelector, key, deleted: true);
            }
        }

        return index >= 0
            ? index
            : throw MissingEntityException("update");
    }

    private int FindSlotIndexForDelete(List<CommitSlot> slots, T entity, int occurrence, bool allowKeyFallback)
    {
        var index = FindByReferenceOccurrence(slots, entity, occurrence);

        if (index < 0 && allowKeyFallback && _keySelector is { } keySelector && keySelector(entity) is { } key)
        {
            index = FindByKey(slots, keySelector, key, deleted: false);
            if (index < 0)
            {
                index = FindByKey(slots, keySelector, key, deleted: true);
            }
        }

        return index >= 0
            ? index
            : throw MissingEntityException("delete");
    }

    private static InvalidOperationException MissingEntityException(string operation) => new(
        $"Can't {operation} the {typeof(T).Name}: the InMemoryRepository holds neither that instance nor one with its key. " +
        "Add it first, or seed the repository with it.");

    private static int FindByReference(List<CommitSlot> slots, T entity, bool deleted)
    {
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if ((slot.State == SlotState.Deleted) == deleted
                && (ReferenceEquals(slot.Entity, entity) || ReferenceEquals(slot.OriginalEntity, entity)))
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindByReferenceOccurrence(List<CommitSlot> slots, T entity, int occurrence)
    {
        var seen = 0;
        var lastDeleted = -1;
        for (var i = 0; i < slots.Count; i++)
        {
            var slot = slots[i];
            if (ReferenceEquals(slot.Entity, entity) || ReferenceEquals(slot.OriginalEntity, entity))
            {
                if (seen == occurrence)
                {
                    return i;
                }

                if (slot.State == SlotState.Deleted)
                {
                    lastDeleted = i;
                }

                seen++;
            }
        }

        return lastDeleted;
    }

    private static int FindByKey(List<CommitSlot> slots, Func<T, object?> keySelector, object key, bool deleted)
    {
        for (var i = 0; i < slots.Count; i++)
        {
            if ((slots[i].State == SlotState.Deleted) == deleted && Equals(keySelector(slots[i].Entity), key))
            {
                return i;
            }
        }

        return -1;
    }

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

    private enum PendingWriteKind : byte
    {
        Add,
        Update,
        Delete,
    }

    private readonly record struct PendingWrite(PendingWriteKind Kind, T Entity, bool BoundToStoredInstance, int Occurrence);

    private enum SlotState : byte
    {
        Unchanged,
        Added,
        Modified,
        Deleted,
    }

    private struct CommitSlot(T entity, SlotState state)
    {
        public T OriginalEntity = entity;
        public T Entity = entity;
        public SlotState State = state;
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
