using System.Diagnostics.CodeAnalysis;
using Microsoft.EntityFrameworkCore.Query;
using OpenSpecification.Paging;

namespace OpenSpecification.EntityFrameworkCore;

/// <inheritdoc/>
public abstract class RepositoryBase<[DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] T> : IRepositoryBase<T>, IUnitOfWork where T : class
{
    /// <summary>
    /// Gets or sets the <see cref="Microsoft.EntityFrameworkCore.DbContext"/> backing this repository.
    /// </summary>
    protected DbContext DbContext { get; set; }

    /// <summary>
    /// Gets or sets the <see cref="ISpecificationEvaluator"/> used to translate specifications into EF Core queries.
    /// </summary>
    protected ISpecificationEvaluator SpecificationEvaluator { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="RepositoryBase{T}"/> class using <see cref="SpecificationEvaluator.Default"/>.
    /// </summary>
    /// <param name="dbContext">The EF Core <see cref="Microsoft.EntityFrameworkCore.DbContext"/>.</param>
    /// <exception cref="ArgumentNullException">If <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    public RepositoryBase(DbContext dbContext)
        : this(dbContext, EntityFrameworkCore.SpecificationEvaluator.Default)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="RepositoryBase{T}"/> class with a custom <see cref="ISpecificationEvaluator"/>.
    /// </summary>
    /// <param name="dbContext">The EF Core <see cref="Microsoft.EntityFrameworkCore.DbContext"/>.</param>
    /// <param name="specificationEvaluator">The specification evaluator used to build EF Core queries.</param>
    /// <exception cref="ArgumentNullException">If <paramref name="dbContext"/> or <paramref name="specificationEvaluator"/> is <see langword="null"/>.</exception>
    public RepositoryBase(DbContext dbContext, ISpecificationEvaluator specificationEvaluator)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(specificationEvaluator);
        DbContext = dbContext;
        SpecificationEvaluator = specificationEvaluator;
    }

    /// <inheritdoc/>
    public virtual async Task<T> AddAsync(T entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();
        DbContext.Set<T>().Add(entity);

        if (AutoSaveChanges)
        {
            await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return entity;
    }

    /// <inheritdoc/>
    public virtual async Task<IEnumerable<T>> AddRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
    {
        var validated = EntityUpdateHelper.ValidateEntityRange(entities, out _);
        cancellationToken.ThrowIfCancellationRequested();

        DbContext.Set<T>().AddRange(validated);

        if (AutoSaveChanges)
        {
            await SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return validated;
    }

    /// <summary>
    /// Updates an entity in the database without forcing whole-graph tracking.
    /// <para>
    /// If <paramref name="entity"/> is already tracked by <see cref="DbContext"/>, its existing change-tracker state is
    /// preserved so only modified properties are written (unchanged entities send no SQL, <see cref="EntityState.Added"/>
    /// entities remain <see cref="EntityState.Added"/>, and root mutations under <c>AutoDetectChangesEnabled = false</c>
    /// are detected via <c>entry.DetectChanges()</c>; in-place mutations to related or <c>OwnsOne</c> entries while
    /// <c>AutoDetectChangesEnabled</c> is <see langword="false"/> require calling <c>DbContext.ChangeTracker.DetectChanges()</c>
    /// or replacing the owned instance). If <paramref name="entity"/> is detached, only the root entity is marked
    /// <see cref="EntityState.Modified"/> (<c>DbContext.Entry(entity).State = EntityState.Modified</c>); navigation
    /// properties and separate <c>OwnsOne</c> owned entity entries are not attached or modified. Callers updating
    /// <c>OwnsOne</c> values should load the entity tracked on a scoped <see cref="DbContext"/>, migrate value objects
    /// to <c>ComplexProperty</c>, or call <c>DbContext.Set&lt;T&gt;().Update(entity)</c>.
    /// </para>
    /// </summary>
    /// <param name="entity">The entity to update.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while waiting for the task to complete.</param>
    /// <returns>
    /// The number of state entries written to the database, or <c>0</c> when <see cref="AutoSaveChanges"/> is <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="entity"/> is <see langword="null"/>.</exception>
    public virtual async Task<int> UpdateAsync(T entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();
        EntityUpdateHelper.StageUpdate(DbContext, entity);

        return AutoSaveChanges
            ? await SaveChangesAsync(cancellationToken).ConfigureAwait(false)
            : 0;
    }

    /// <summary>
    /// Updates the given entities in the database without forcing whole-graph tracking.
    /// <para>
    /// For each entity, if it is already tracked by <see cref="DbContext"/>, its existing change-tracker state is preserved
    /// so only modified properties are written (when <c>AutoDetectChangesEnabled</c> is <see langword="false"/>, in-place
    /// mutations to related or <c>OwnsOne</c> entries require calling <c>DbContext.ChangeTracker.DetectChanges()</c> or
    /// replacing the owned instance); if it is detached, only the root entity is marked <see cref="EntityState.Modified"/>
    /// (<c>DbContext.Entry(entity).State = EntityState.Modified</c>) without attaching or modifying navigation properties or
    /// separate <c>OwnsOne</c> owned entity entries. Callers updating <c>OwnsOne</c> values should load entities tracked on
    /// a scoped <see cref="DbContext"/>, migrate value objects to <c>ComplexProperty</c>, or call
    /// <c>DbContext.Set&lt;T&gt;().UpdateRange(entities)</c>.
    /// </para>
    /// </summary>
    /// <param name="entities">The entities to update.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while waiting for the task to complete.</param>
    /// <returns>
    /// The number of state entries written to the database, or <c>0</c> when <see cref="AutoSaveChanges"/> is <see langword="false"/>.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="entities"/> is <see langword="null"/> or contains a <see langword="null"/> element.</exception>
    public virtual async Task<int> UpdateRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
    {
        var validated = EntityUpdateHelper.ValidateUpdateRange(entities);
        cancellationToken.ThrowIfCancellationRequested();
        EntityUpdateHelper.StageUpdateRange(DbContext, validated);

        return AutoSaveChanges
            ? await SaveChangesAsync(cancellationToken).ConfigureAwait(false)
            : 0;
    }

    /// <inheritdoc/>
    public virtual async Task<int> DeleteAsync(T entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();
        DbContext.Set<T>().Remove(entity);

        return AutoSaveChanges
            ? await SaveChangesAsync(cancellationToken).ConfigureAwait(false)
            : 0;
    }

    /// <inheritdoc/>
    public virtual async Task<int> DeleteRangeAsync(IEnumerable<T> entities, CancellationToken cancellationToken = default)
    {
        var validated = EntityUpdateHelper.ValidateEntityRange(entities, out _);
        cancellationToken.ThrowIfCancellationRequested();
        DbContext.Set<T>().RemoveRange(validated);

        return AutoSaveChanges
            ? await SaveChangesAsync(cancellationToken).ConfigureAwait(false)
            : 0;
    }

    /// <inheritdoc/>
    public virtual async Task<int> DeleteRangeAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(DeleteRangeAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        cancellationToken.ThrowIfCancellationRequested();

        var entities = await ApplySpecification(specification).AsTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
        DbContext.Set<T>().RemoveRange(entities);

        return AutoSaveChanges
            ? await SaveChangesAsync(cancellationToken).ConfigureAwait(false)
            : 0;
    }

    /// <summary>
    /// Deletes all entities of <typeparamref name="T" /> that match the <paramref name="specification" /> directly in the
    /// database without loading them into the change tracker.
    /// <para>
    /// Evaluates the full specification (including <c>Where</c>, <c>Search</c>, <c>OrderBy</c>, <c>Skip</c>, <c>Take</c>,
    /// <c>IgnoreQueryFilters</c>, and <c>TagWith</c>). Specifications defining a <c>PostProcessingAction</c> throw
    /// <see cref="NotSupportedException"/> before executing SQL. Executes immediately against the database regardless of
    /// <see cref="AutoSaveChanges" /> and does not call <see cref="SaveChangesAsync" />, while enlisting in any active
    /// <see cref="DbContext" /> transaction.
    /// </para>
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the total number of rows deleted in the database.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification" /> is <see langword="null" />.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification" /> is a projection specification (<see cref="ISpecification{T, TResult}" />) or defines a <c>PostProcessingAction</c>.</exception>
    public virtual async Task<int> ExecuteDeleteAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(ExecuteDeleteAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        cancellationToken.ThrowIfCancellationRequested();
        return await ApplySpecification(specification).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Updates all entities of <typeparamref name="T" /> that match the <paramref name="specification" /> directly in the
    /// database without loading them into the change tracker.
    /// <para>
    /// Evaluates the full specification (including <c>Where</c>, <c>Search</c>, <c>OrderBy</c>, <c>Skip</c>, <c>Take</c>,
    /// <c>IgnoreQueryFilters</c>, and <c>TagWith</c>). Specifications defining a <c>PostProcessingAction</c> throw
    /// <see cref="NotSupportedException"/> before executing SQL. Executes immediately against the database regardless of
    /// <see cref="AutoSaveChanges" /> and does not call <see cref="SaveChangesAsync" />, while enlisting in any active
    /// <see cref="DbContext" /> transaction.
    /// </para>
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="setPropertyCalls">A collection of set property statements specifying properties to update.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the total number of rows updated in the database.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification" /> or <paramref name="setPropertyCalls" /> is <see langword="null" />.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification" /> is a projection specification (<see cref="ISpecification{T, TResult}" />) or defines a <c>PostProcessingAction</c>.</exception>
    public virtual async Task<int> ExecuteUpdateAsync(
        ISpecification<T> specification,
        Action<UpdateSettersBuilder<T>> setPropertyCalls,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(setPropertyCalls);
        PostProcessingGuard.EnsureNotSet(specification, nameof(ExecuteUpdateAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        cancellationToken.ThrowIfCancellationRequested();
        return await ApplySpecification(specification).ExecuteUpdateAsync(setPropertyCalls, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return await DbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<T?> GetByIdAsync<TId>(TId id, CancellationToken cancellationToken = default) where TId : notnull
    {
        return await DbContext.Set<T>().FindAsync(new object[] { id }, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<T?> FirstOrDefaultAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
        return await ApplySpecification(specification).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<TResult?> FirstOrDefaultAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
        return await ApplySpecification(specification).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<T?> SingleOrDefaultAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
        return await ApplySpecification(specification).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<TResult?> SingleOrDefaultAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
        return await ApplySpecification(specification).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<List<T>> ListAsync(CancellationToken cancellationToken = default)
    {
        return await DbContext.Set<T>().ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<List<T>> ListAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        var queryResult = await ApplySpecification(specification).ToListAsync(cancellationToken).ConfigureAwait(false);

        return specification.PostProcessingAction is null
            ? queryResult
            : specification.PostProcessingAction(queryResult).AsList();
    }

    /// <inheritdoc/>
    public virtual async Task<List<TResult>> ListAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureEntityActionNotSet(specification, nameof(ListAsync));

        var queryResult = await ApplySpecification(specification).ToListAsync(cancellationToken).ConfigureAwait(false);

        return specification.PostProcessingAction is null
            ? queryResult
            : specification.PostProcessingAction(queryResult).AsList();
    }

    /// <inheritdoc/>
    public virtual async Task<int> CountAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
        return await ApplySpecification(specification, SpecificationEvaluationStage.CriteriaOnly).CountAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        return await DbContext.Set<T>().CountAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<bool> AnyAsync(ISpecification<T> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
        return await ApplySpecification(specification, SpecificationEvaluationStage.CriteriaOnly).AnyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual async Task<bool> AnyAsync(CancellationToken cancellationToken = default)
    {
        return await DbContext.Set<T>().AnyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Specifications defining a <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before executing SQL.
    /// </remarks>
    public virtual async Task<int> CountAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
        return await PagedQuery.CountAsync(ApplySpecification(specification, SpecificationEvaluationStage.CriteriaOnly), specification, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Specifications defining a <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before executing SQL.
    /// </remarks>
    public virtual async Task<bool> AnyAsync<TResult>(ISpecification<T, TResult> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
        return await PagedQuery.AnyAsync(ApplySpecification(specification, SpecificationEvaluationStage.CriteriaOnly), specification, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Counts the entities that match the <paramref name="specification"/>'s criteria, then returns the page of them that
    /// <paramref name="filter"/> asks for, with the page's details. An out-of-range page or page size is clamped to the
    /// pages that exist, as <see cref="Pagination.Create"/> says.
    /// <para>
    /// The count evaluates the criteria only, as CountAsync does. The page applies the rest of the specification too.
    /// Specifications defining a <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before executing SQL.
    /// </para>
    /// </summary>
    /// <param name="specification">The encapsulated query logic. It can't have Skip, Take, or a PostProcessingAction.</param>
    /// <param name="filter">The page and page size the caller asks for.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the page and its details.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification"/> or <paramref name="filter"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> has Skip or Take.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines a <c>PostProcessingAction</c>.</exception>
    /// <remarks>The default page size and the page size limit are <see cref="PaginationSettings"/>'s.</remarks>
    public virtual async Task<PagedResult<T>> PagedListAsync(ISpecification<T> specification, IPagingFilter filter, CancellationToken cancellationToken = default)
    {
        specification.EnsurePageable(filter, PaginationSettings, nameof(PagedListAsync));
        return await PagedQuery.ToPagedResultAsync(ApplySpecification(specification, SpecificationEvaluationStage.CriteriaOnly), ApplySpecification(specification), filter, PaginationSettings, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Counts the results that match the <paramref name="specification"/>'s criteria, then returns the page of its
    /// projections that <paramref name="filter"/> asks for, with the page's details. An out-of-range page or page size
    /// is clamped to the pages that exist, as <see cref="Pagination.Create"/> says.
    /// <para>
    /// The count evaluates the criteria only, as CountAsync does, and counts one result per entity for a Select. For a
    /// SelectMany, it counts the flattened results; for a GroupBy, it counts the surviving groups; and when Distinct is
    /// enabled it counts the distinct projected results, which are what the pages hold. The page applies the rest of the
    /// specification too. Specifications defining an entity-level or projection-level <c>PostProcessingAction</c> throw
    /// <see cref="NotSupportedException"/> before executing SQL.
    /// </para>
    /// </summary>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="specification">The encapsulated query logic. It can't have Skip, Take, or a PostProcessingAction.</param>
    /// <param name="filter">The page and page size the caller asks for.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the page and its details.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification"/> or <paramref name="filter"/> is null.</exception>
    /// <exception cref="ArgumentException">If <paramref name="specification"/> has Skip or Take.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification"/> defines an entity-level or projection-level <c>PostProcessingAction</c>.</exception>
    /// <remarks>The default page size and the page size limit are <see cref="PaginationSettings"/>'s.</remarks>
    public virtual async Task<PagedResult<TResult>> PagedListAsync<TResult>(ISpecification<T, TResult> specification, IPagingFilter filter, CancellationToken cancellationToken = default)
    {
        specification.EnsurePageable(filter, PaginationSettings, nameof(PagedListAsync));
        return await PagedQuery.ToPagedResultAsync(ApplySpecification(specification, SpecificationEvaluationStage.CriteriaOnly), ApplySpecification(specification), specification, filter, PaginationSettings, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public virtual IAsyncEnumerable<T> AsAsyncEnumerable(ISpecification<T> specification)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return ApplySpecification(specification).AsAsyncEnumerable();
    }

    /// <inheritdoc/>
    public virtual IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<T, TResult> specification)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return ApplySpecification(specification).AsAsyncEnumerable();
    }

    /// <summary>
    /// Gets a value indicating whether write methods call <see cref="SaveChangesAsync"/> automatically.
    /// Override and return <see langword="false"/> to stage changes on <see cref="DbContext"/> and commit them
    /// explicitly as a Unit of Work. The default is <see langword="true"/>.
    /// </summary>
    protected virtual bool AutoSaveChanges => true;

    /// <summary>
    /// Gets the default page size and the page size limit that PagedListAsync uses. Override it to give this
    /// repository its own. The default is <see cref="PaginationSettings.Default"/>.
    /// </summary>
    protected virtual PaginationSettings PaginationSettings => PaginationSettings.Default;

    /// <summary>
    /// Filters the entities  of <typeparamref name="T"/>, to those that match the encapsulated query logic of the
    /// <paramref name="specification"/>.
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="stage">The evaluation stage controlling which partial evaluators participate.</param>
    /// <returns>The filtered entities as an <see cref="IQueryable{T}"/>.</returns>
    protected virtual IQueryable<T> ApplySpecification(ISpecification<T> specification, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
    {
        ArgumentNullException.ThrowIfNull(specification);
        EntityFrameworkCore.SpecificationEvaluator.ThrowIfInvalidStage(stage);
        return SpecificationEvaluator.GetQuery(DbContext.Set<T>().AsQueryable(), specification, stage);
    }

    /// <summary>
    /// Filters all entities of <typeparamref name="T" />, that matches the encapsulated query logic of the
    /// <paramref name="specification"/>, from the database.
    /// <para>
    /// Projects each entity into a new form, being <typeparamref name="TResult" />.
    /// </para>
    /// </summary>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <returns>The filtered projected entities as an <see cref="IQueryable{TResult}">IQueryable&lt;TResult&gt;</see>.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Delegates directly to <see cref="ISpecificationEvaluator.GetQuery{T, TResult}(IQueryable{T}, ISpecification{T, TResult})"/>
    /// rather than calling the entity <see cref="ApplySpecification(ISpecification{T}, SpecificationEvaluationStage)"/> overload.
    /// Subclasses that scope queries (for example, by tenant) across projected results should override both
    /// <c>ApplySpecification</c> overloads or override <see cref="EntityFrameworkCore.SpecificationEvaluator.GetQuery{T}(IQueryable{T}, ISpecification{T}, SpecificationEvaluationStage)"/>.
    /// </remarks>
    protected virtual IQueryable<TResult> ApplySpecification<TResult>(ISpecification<T, TResult> specification)
    {
        ArgumentNullException.ThrowIfNull(specification);
        return SpecificationEvaluator.GetQuery(DbContext.Set<T>().AsQueryable(), specification);
    }
}
