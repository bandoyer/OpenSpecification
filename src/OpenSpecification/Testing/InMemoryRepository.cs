using System.Collections;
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

    // Committed rows, each wrapped in an immutable RowEntry so duplicate references and staged spec deletes retain
    // distinct slot identity. A commit writes a new list and swaps it in, so an active enumeration never sees a write
    // and a failed write leaves the committed rows unchanged.
    private List<RowEntry> _rows;
    private List<T> _entities;
    private ReadOnlyCollection<T> _saved;

    // What queries read: a ReadOnlyCollection<T> snapshot so LINQ ICollection<T>/IList<T> fast paths apply
    // and a PostProcessingAction can't mutate the store.
    private IReadOnlyList<T> Saved => _saved;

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
        var initial = seed is null ? [] : ToListOrThrow(seed, nameof(seed));
        _rows = new List<RowEntry>(initial.Count);
        for (var i = 0; i < initial.Count; i++)
        {
            _rows.Add(new RowEntry(initial[i]));
        }

        _entities = initial;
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
            if (entities is MatchedEntityList matched)
            {
                return Task.FromResult(WriteMatchedDeletes(matched.Matches, cancellationToken));
            }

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

            var matched = EvaluateMatchingRows(specification);
            return DeleteRangeAsync(MatchedEntityList.Create(matched), cancellationToken);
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

            var deleted = EvaluateMatchingRows(specification);
            cancellationToken.ThrowIfCancellationRequested();

            if (deleted.Count > 0)
            {
                var toRemove = new HashSet<RowEntry>(deleted.Count, ReferenceEqualityComparer.Instance);
                for (var i = 0; i < deleted.Count; i++)
                {
                    var entry = deleted[i].Entry ?? throw MissingEntityException("delete");
                    toRemove.Add(entry);
                }

                var nextRows = new List<RowEntry>(_rows.Count - toRemove.Count);
                for (var i = 0; i < _rows.Count; i++)
                {
                    if (!toRemove.Contains(_rows[i]))
                    {
                        nextRows.Add(_rows[i]);
                    }
                }
                SwapRows(nextRows);
                return Task.FromResult(toRemove.Count);
            }

            return Task.FromResult(0);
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

            for (var i = 0; i < _entities.Count; i++)
            {
                var entity = _entities[i];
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
            return Task.FromResult(new List<T>(_entities));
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
            return Task.FromResult(_rows.Count);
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
            return Task.FromResult(_rows.Count > 0);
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

    private void SwapRows(List<RowEntry> nextRows)
    {
        var nextEntities = new List<T>(nextRows.Count);
        for (var i = 0; i < nextRows.Count; i++)
        {
            nextEntities.Add(nextRows[i].Entity);
        }

        _rows = nextRows;
        _entities = nextEntities;
        _saved = nextEntities.AsReadOnly();
    }

    private int Write(PendingWriteKind kind, T entity, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var boundEntry = !AutoSaveChanges && kind != PendingWriteKind.Add ? FindFirstStoredEntry(entity) : null;
        var write = new PendingWrite(kind, entity, ExactTarget: null, BoundEntry: boundEntry);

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

        if (!AutoSaveChanges)
        {
            Dictionary<T, RowEntry>? firstStoredByEntity = null;
            if (kind != PendingWriteKind.Add && entities.Count > 1 && _rows.Count > 0)
            {
                firstStoredByEntity = new Dictionary<T, RowEntry>(_rows.Count, ReferenceEqualityComparer.Instance);
                for (var i = 0; i < _rows.Count; i++)
                {
                    firstStoredByEntity.TryAdd(_rows[i].Entity, _rows[i]);
                }
            }

            for (var i = 0; i < entities.Count; i++)
            {
                var entity = entities[i];
                RowEntry? boundEntry = null;
                if (kind != PendingWriteKind.Add)
                {
                    if (firstStoredByEntity is not null)
                    {
                        firstStoredByEntity.TryGetValue(entity, out boundEntry);
                    }
                    else
                    {
                        boundEntry = FindFirstStoredEntry(entity);
                    }
                }

                _pendingWrites.Add(new PendingWrite(kind, entity, ExactTarget: null, BoundEntry: boundEntry));
            }
            return 0;
        }

        var batch = new List<PendingWrite>(entities.Count);
        for (var i = 0; i < entities.Count; i++)
        {
            batch.Add(new PendingWrite(kind, entities[i], ExactTarget: null, BoundEntry: null));
        }

        return Commit(batch);
    }

    private int WriteMatchedDeletes(List<MatchedRow> matches, CancellationToken cancellationToken)
    {
        for (var i = 0; i < matches.Count; i++)
        {
            if (matches[i].Entity is null)
            {
                throw new ArgumentNullException("entities", "The entities can't contain null.");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();

        if (matches.Count == 0)
        {
            return 0;
        }

        if (!AutoSaveChanges)
        {
            for (var i = 0; i < matches.Count; i++)
            {
                var match = matches[i];
                _pendingWrites.Add(new PendingWrite(PendingWriteKind.Delete, match.Entity, ExactTarget: match.Entry, BoundEntry: null));
            }
            return 0;
        }

        var batch = new List<PendingWrite>(matches.Count);
        for (var i = 0; i < matches.Count; i++)
        {
            var match = matches[i];
            batch.Add(new PendingWrite(PendingWriteKind.Delete, match.Entity, ExactTarget: match.Entry, BoundEntry: null));
        }

        return Commit(batch);
    }

    private RowEntry? FindFirstStoredEntry(T entity)
    {
        for (var i = 0; i < _rows.Count; i++)
        {
            if (ReferenceEquals(_rows[i].Entity, entity))
            {
                return _rows[i];
            }
        }

        return null;
    }

    private List<MatchedRow> EvaluateMatchingRows(ISpecification<T> specification)
    {
        if (_rows.Count == 0)
        {
            var matchedWhenEmpty = _evaluator.Evaluate(Saved, specification).ToList();
            var emptyResult = new List<MatchedRow>(matchedWhenEmpty.Count);
            for (var i = 0; i < matchedWhenEmpty.Count; i++)
            {
                emptyResult.Add(new MatchedRow(matchedWhenEmpty[i], Entry: null));
            }
            return emptyResult;
        }

        var entryByEntity = new Dictionary<T, RowEntry>(_rows.Count, ReferenceEqualityComparer.Instance);
        var hasDuplicateReferences = false;
        for (var i = 0; i < _rows.Count; i++)
        {
            if (!entryByEntity.TryAdd(_rows[i].Entity, _rows[i]))
            {
                hasDuplicateReferences = true;
                break;
            }
        }

        if (!hasDuplicateReferences)
        {
            var matchedEntities = _evaluator.Evaluate(Saved, specification).ToList();
            var result = new List<MatchedRow>(matchedEntities.Count);
            for (var i = 0; i < matchedEntities.Count; i++)
            {
                var entity = matchedEntities[i];
                RowEntry? entry = null;
                if (entity is not null)
                {
                    entryByEntity.TryGetValue(entity, out entry);
                }
                result.Add(new MatchedRow(entity!, entry));
            }
            return result;
        }

        if (_evaluator.UsesDefaultEvaluators)
        {
            return EvaluateMatchingRowsWithDuplicateReferences(_rows, specification);
        }

        var queues = new Dictionary<T, Queue<RowEntry>>(ReferenceEqualityComparer.Instance);
        var lastByEntity = new Dictionary<T, RowEntry>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            if (!queues.TryGetValue(row.Entity, out var queue))
            {
                queue = new Queue<RowEntry>();
                queues[row.Entity] = queue;
            }
            queue.Enqueue(row);
            lastByEntity[row.Entity] = row;
        }

        var customMatched = _evaluator.Evaluate(Saved, specification).ToList();
        var customResult = new List<MatchedRow>(customMatched.Count);
        for (var i = 0; i < customMatched.Count; i++)
        {
            var entity = customMatched[i];
            RowEntry? entry = null;
            if (entity is not null && queues.TryGetValue(entity, out var queue))
            {
                entry = queue.Count > 0 ? queue.Dequeue() : lastByEntity[entity];
            }
            customResult.Add(new MatchedRow(entity!, entry));
        }

        return customResult;
    }

    private static List<MatchedRow> EvaluateMatchingRowsWithDuplicateReferences(List<RowEntry> rows, ISpecification<T> specification)
    {
        var tracker = new TrackingRowSource(rows);
        IEnumerable<T> filtered = WhereEvaluator.Instance.Evaluate(tracker, specification);
        filtered = SearchMemoryEvaluator.Instance.Evaluate(filtered, specification);
        filtered = DistinctEvaluator.Instance.Evaluate(filtered, specification);

        var capture = new CapturingRowSource(filtered, tracker);
        var ordered = OrderEvaluator.Instance.Evaluate(capture, specification);

        var result = new List<MatchedRow>();
        if (ReferenceEquals(ordered, capture))
        {
            foreach (var _ in PaginationEvaluator.Instance.Evaluate(ordered, specification))
            {
                var row = tracker.CurrentRow!;
                result.Add(new MatchedRow(row.Entity, row));
            }

            return result;
        }

        if (specification.Take == 0)
        {
            return result;
        }

        var queues = capture.EnableQueuing();
        var skip = specification.Skip > 0 ? specification.Skip : 0;
        var take = specification.Take;
        var skipped = 0;
        var taken = 0;

        foreach (var item in ordered)
        {
            var row = queues[item].Dequeue();
            if (skipped < skip)
            {
                skipped++;
                continue;
            }

            result.Add(new MatchedRow(row.Entity, row));
            if (take >= 0 && ++taken >= take)
            {
                break;
            }
        }

        return result;
    }

    private int Commit(IReadOnlyList<PendingWrite> writes)
    {
        if (writes.Count == 0)
        {
            return 0;
        }

        var slots = new List<CommitSlot>(_rows.Count + writes.Count);
        for (var i = 0; i < _rows.Count; i++)
        {
            var entry = _rows[i];
            slots.Add(new CommitSlot(entry, entry.Entity, SlotState.Unchanged));
        }

        HashSet<T>? addedRefs = null;
        HashSet<T>? cancelledAddedEntities = null;

        for (var i = 0; i < writes.Count; i++)
        {
            var write = writes[i];
            switch (write.Kind)
            {
                case PendingWriteKind.Add:
                    addedRefs ??= new HashSet<T>(ReferenceEqualityComparer.Instance);
                    if (addedRefs.Add(write.Entity))
                    {
                        cancelledAddedEntities?.Remove(write.Entity);
                        slots.Add(new CommitSlot(new RowEntry(write.Entity), write.Entity, SlotState.Added));
                    }
                    break;

                case PendingWriteKind.Update:
                {
                    var index = FindSlotIndex(slots, write, "update", cancelledAddedEntities);
                    var slot = slots[index];
                    if (slot.State != SlotState.Deleted)
                    {
                        if (slot.State == SlotState.Added && !ReferenceEquals(slot.Entity, write.Entity))
                        {
                            addedRefs?.Remove(slot.Entity);
                            addedRefs?.Add(write.Entity);
                            (slot.ReplacedAddedEntities ??= []).Add(slot.Entity);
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
                    var index = FindSlotIndex(slots, write, "delete", cancelledAddedEntities);
                    var slot = slots[index];
                    if (slot.State == SlotState.Added)
                    {
                        addedRefs?.Remove(slot.Entity);
                        cancelledAddedEntities ??= new HashSet<T>(ReferenceEqualityComparer.Instance);
                        cancelledAddedEntities.Add(slot.Entity);
                        if (slot.ReplacedAddedEntities is { } replaced)
                        {
                            for (var r = 0; r < replaced.Count; r++)
                            {
                                cancelledAddedEntities.Add(replaced[r]);
                            }
                        }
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

        var nextRows = new List<RowEntry>(slots.Count);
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
                nextRows.Add(ReferenceEquals(slot.Entry.Entity, slot.Entity) ? slot.Entry : new RowEntry(slot.Entity));
            }
        }

        SwapRows(nextRows);
        return affected;
    }

    private int FindSlotIndex(List<CommitSlot> slots, PendingWrite write, string operation, HashSet<T>? cancelledAddedEntities)
    {
        if (write.ExactTarget is { } exactTarget)
        {
            var targetIndex = FindByEntry(slots, exactTarget);
            return targetIndex >= 0 ? targetIndex : throw MissingEntityException(operation);
        }

        // Strict priority: Live Entity -> Deleted Entity -> BoundEntry -> Key (when unbound and not a cancelled Added entity).
        var index = FindByEntityReference(slots, write.Entity, deleted: false);
        if (index < 0)
        {
            index = FindByEntityReference(slots, write.Entity, deleted: true);
        }

        if (index < 0 && write.BoundEntry is { } boundEntry)
        {
            index = FindByEntry(slots, boundEntry);
            return index >= 0 ? index : throw MissingEntityException(operation);
        }

        if (index < 0
            && (cancelledAddedEntities is null || !cancelledAddedEntities.Contains(write.Entity))
            && _keySelector is { } keySelector
            && keySelector(write.Entity) is { } key)
        {
            index = FindByKey(slots, keySelector, key, deleted: false);
            if (index < 0)
            {
                index = FindByKey(slots, keySelector, key, deleted: true);
            }
        }

        return index >= 0 ? index : throw MissingEntityException(operation);
    }

    private static InvalidOperationException MissingEntityException(string operation) => new(
        $"Can't {operation} the {typeof(T).Name}: the InMemoryRepository holds neither that instance nor one with its key. " +
        "Add it first, or seed the repository with it.");

    private static int FindByEntry(List<CommitSlot> slots, RowEntry entry)
    {
        for (var i = 0; i < slots.Count; i++)
        {
            if (ReferenceEquals(slots[i].Entry, entry))
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindByEntityReference(List<CommitSlot> slots, T entity, bool deleted)
    {
        for (var i = 0; i < slots.Count; i++)
        {
            if ((slots[i].State == SlotState.Deleted) == deleted && ReferenceEquals(slots[i].Entity, entity))
            {
                return i;
            }
        }

        return -1;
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

    private sealed class RowEntry(T entity)
    {
        public T Entity { get; } = entity;
    }

    private readonly record struct MatchedRow(T Entity, RowEntry? Entry);

    private sealed class MatchedEntityList(List<T> entities, List<MatchedRow> matches) : ReadOnlyCollection<T>(entities)
    {
        public List<MatchedRow> Matches { get; } = matches;

        public static MatchedEntityList Create(List<MatchedRow> matches)
        {
            var entities = new List<T>(matches.Count);
            for (var i = 0; i < matches.Count; i++)
            {
                entities.Add(matches[i].Entity);
            }

            return new MatchedEntityList(entities, matches);
        }
    }

    private sealed class TrackingRowSource(List<RowEntry> rows) : IEnumerable<T>
    {
        public RowEntry? CurrentRow { get; private set; }

        public IEnumerator<T> GetEnumerator()
        {
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                CurrentRow = row;
                yield return row.Entity;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class CapturingRowSource(IEnumerable<T> source, TrackingRowSource tracker) : IEnumerable<T>
    {
        private Dictionary<T, Queue<RowEntry>>? _queues;

        public Dictionary<T, Queue<RowEntry>> EnableQueuing()
        {
            _queues = new Dictionary<T, Queue<RowEntry>>(ReferenceEqualityComparer.Instance);
            return _queues;
        }

        public IEnumerator<T> GetEnumerator()
        {
            foreach (var item in source)
            {
                if (_queues is not null)
                {
                    if (!_queues.TryGetValue(item, out var queue))
                    {
                        queue = new Queue<RowEntry>();
                        _queues[item] = queue;
                    }
                    queue.Enqueue(tracker.CurrentRow!);
                }

                yield return item;
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private enum PendingWriteKind : byte
    {
        Add,
        Update,
        Delete,
    }

    private readonly record struct PendingWrite(
        PendingWriteKind Kind,
        T Entity,
        RowEntry? ExactTarget,
        RowEntry? BoundEntry);

    private enum SlotState : byte
    {
        Unchanged,
        Added,
        Modified,
        Deleted,
    }

    private struct CommitSlot(RowEntry entry, T entity, SlotState state)
    {
        public RowEntry Entry = entry;
        public T Entity = entity;
        public SlotState State = state;
        public List<T>? ReplacedAddedEntities;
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
