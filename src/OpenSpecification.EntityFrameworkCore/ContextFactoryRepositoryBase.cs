using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Query;
using OpenSpecification.Paging;

namespace OpenSpecification.EntityFrameworkCore;

/// <summary>
/// A repository for <typeparamref name="TEntity"/> that creates a <typeparamref name="TContext"/> from an
/// <see cref="IDbContextFactory{TContext}"/> for each call and disposes it when the call ends (for
/// <c>AsAsyncEnumerable</c>, for each enumeration, when the enumeration ends), so it suits long-lived consumers such as
/// Blazor components. Each write saves on its own context before returning, so this repository has no unit of work and
/// doesn't implement <see cref="IUnitOfWork"/>. Every public method is virtual, and the change-tracked writes save
/// through <see cref="SaveChangesAsync(TContext, CancellationToken)"/>.
/// </summary>
/// <typeparam name="TEntity">The type of entity being operated on by this repository.</typeparam>
/// <typeparam name="TContext">The <see cref="DbContext"/> the factory creates.</typeparam>
public abstract class ContextFactoryRepositoryBase<
    [DynamicallyAccessedMembers(EfCoreTrimAnnotations.EntityMemberTypes)] TEntity,
    [DynamicallyAccessedMembers(EfCoreTrimAnnotations.ContextMemberTypes)] TContext> : IRepositoryBase<TEntity>
  where TEntity : class
  where TContext : DbContext
{
    /// <summary>
    /// Gets the <see cref="IDbContextFactory{TContext}"/> used to create a <typeparamref name="TContext"/> per operation.
    /// </summary>
    protected IDbContextFactory<TContext> DbContextFactory { get; }

    /// <summary>
    /// Gets the <see cref="ISpecificationEvaluator"/> used to evaluate specifications against the database.
    /// </summary>
    protected ISpecificationEvaluator SpecificationEvaluator { get; }

    /// <summary>
    /// Initializes a new instance using <see cref="EntityFrameworkCore.SpecificationEvaluator.Default"/>.
    /// </summary>
    /// <param name="dbContextFactory">The factory used to create a <typeparamref name="TContext"/> per call.</param>
    /// <exception cref="ArgumentNullException">If <paramref name="dbContextFactory"/> is <see langword="null"/>.</exception>
    public ContextFactoryRepositoryBase(IDbContextFactory<TContext> dbContextFactory)
      : this(dbContextFactory, EntityFrameworkCore.SpecificationEvaluator.Default)
    {
    }

    /// <summary>
    /// Initializes a new instance with the given <paramref name="dbContextFactory"/> and <paramref name="specificationEvaluator"/>.
    /// </summary>
    /// <param name="dbContextFactory">The factory used to create a <typeparamref name="TContext"/> per call.</param>
    /// <param name="specificationEvaluator">The evaluator used to apply specifications to queries.</param>
    /// <exception cref="ArgumentNullException">If <paramref name="dbContextFactory"/> or <paramref name="specificationEvaluator"/> is <see langword="null"/>.</exception>
    public ContextFactoryRepositoryBase(IDbContextFactory<TContext> dbContextFactory,
      ISpecificationEvaluator specificationEvaluator)
    {
        ArgumentNullException.ThrowIfNull(dbContextFactory);
        ArgumentNullException.ThrowIfNull(specificationEvaluator);
        DbContextFactory = dbContextFactory;
        SpecificationEvaluator = specificationEvaluator;
    }

    /// <inheritdoc/>
    public virtual async Task<TEntity?> GetByIdAsync<TId>(TId id, CancellationToken cancellationToken = default) where TId : notnull
    {
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await dbContext.Set<TEntity>().FindAsync(new object[] { id }, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public virtual async Task<TEntity?> FirstOrDefaultAsync(ISpecification<TEntity> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await ApplySpecification(specification, dbContext).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public virtual async Task<TResult?> FirstOrDefaultAsync<TResult>(ISpecification<TEntity, TResult> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(FirstOrDefaultAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await ApplySpecification(specification, dbContext).FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public virtual async Task<TEntity?> SingleOrDefaultAsync(ISpecification<TEntity> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await ApplySpecification(specification, dbContext).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public virtual async Task<TResult?> SingleOrDefaultAsync<TResult>(ISpecification<TEntity, TResult> specification,
      CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(SingleOrDefaultAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await ApplySpecification(specification, dbContext).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public virtual async Task<List<TEntity>> ListAsync(CancellationToken cancellationToken = default)
    {
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await dbContext.Set<TEntity>().ToListAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public virtual async Task<List<TEntity>> ListAsync(ISpecification<TEntity> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var queryResult = await ApplySpecification(specification, dbContext).ToListAsync(cancellationToken).ConfigureAwait(false);

            return specification.PostProcessingAction is null
                ? queryResult
                : specification.PostProcessingAction(queryResult).AsList();
        }
    }

    /// <inheritdoc/>
    public virtual async Task<List<TResult>> ListAsync<TResult>(ISpecification<TEntity, TResult> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureEntityActionNotSet(specification, nameof(ListAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var queryResult = await ApplySpecification(specification, dbContext).ToListAsync(cancellationToken).ConfigureAwait(false);

            return specification.PostProcessingAction is null
                ? queryResult
                : specification.PostProcessingAction(queryResult).AsList();
        }
    }

    /// <inheritdoc/>
    public virtual async Task<int> CountAsync(ISpecification<TEntity> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await ApplySpecification(specification, dbContext, SpecificationEvaluationStage.CriteriaOnly).CountAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public virtual async Task<int> CountAsync(CancellationToken cancellationToken = default)
    {
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await dbContext.Set<TEntity>().CountAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public virtual async Task<bool> AnyAsync(ISpecification<TEntity> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await ApplySpecification(specification, dbContext, SpecificationEvaluationStage.CriteriaOnly).AnyAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public virtual async Task<bool> AnyAsync(CancellationToken cancellationToken = default)
    {
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await dbContext.Set<TEntity>().AnyAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Specifications defining a <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before creating a
    /// context or executing SQL.
    /// </remarks>
    public virtual async Task<int> CountAsync<TResult>(ISpecification<TEntity, TResult> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(CountAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await PagedQuery.CountAsync(ApplySpecification(specification, dbContext, SpecificationEvaluationStage.CriteriaOnly), specification, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Specifications defining a <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before creating a
    /// context or executing SQL.
    /// </remarks>
    public virtual async Task<bool> AnyAsync<TResult>(ISpecification<TEntity, TResult> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AnyAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await PagedQuery.AnyAsync(ApplySpecification(specification, dbContext, SpecificationEvaluationStage.CriteriaOnly), specification, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Counts the entities that match the <paramref name="specification"/>'s criteria, then returns the page of them that
    /// <paramref name="filter"/> asks for, with the page's details. An out-of-range page or page size is clamped to the
    /// pages that exist, as <see cref="Pagination.Create"/> says.
    /// <para>
    /// The count evaluates the criteria only, as CountAsync does. The page applies the rest of the specification too.
    /// Specifications defining a <c>PostProcessingAction</c> throw <see cref="NotSupportedException"/> before creating a context or executing SQL.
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
    public virtual async Task<PagedResult<TEntity>> PagedListAsync(ISpecification<TEntity> specification, IPagingFilter filter, CancellationToken cancellationToken = default)
    {
        specification.EnsurePageable(filter, PaginationSettings, nameof(PagedListAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await PagedQuery.ToPagedResultAsync(ApplySpecification(specification, dbContext, SpecificationEvaluationStage.CriteriaOnly), ApplySpecification(specification, dbContext), filter, PaginationSettings, cancellationToken).ConfigureAwait(false);
        }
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
    /// <see cref="NotSupportedException"/> before creating a context or executing SQL.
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
    public virtual async Task<PagedResult<TResult>> PagedListAsync<TResult>(ISpecification<TEntity, TResult> specification, IPagingFilter filter, CancellationToken cancellationToken = default)
    {
        specification.EnsurePageable(filter, PaginationSettings, nameof(PagedListAsync));
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await PagedQuery.ToPagedResultAsync(ApplySpecification(specification, dbContext, SpecificationEvaluationStage.CriteriaOnly), ApplySpecification(specification, dbContext), specification, filter, PaginationSettings, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc/>
    public virtual IAsyncEnumerable<TEntity> AsAsyncEnumerable(ISpecification<TEntity> specification)
    {
        // Here, since the iterator below runs nothing until the caller enumerates.
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return AsAsyncEnumerableCore(dbContext => ApplySpecification(specification, dbContext), default);
    }

    /// <inheritdoc/>
    public virtual IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<TEntity, TResult> specification)
    {
        // Here, since the iterator below runs nothing until the caller enumerates.
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(AsAsyncEnumerable));
        return AsAsyncEnumerableCore(dbContext => ApplySpecification(specification, dbContext), default);
    }

    // An async iterator, so each enumeration creates its own context and disposes it when the enumeration ends, the
    // caller stops early, or the token from WithCancellation is cancelled. The query runs once the context exists.
    private async IAsyncEnumerable<TResult> AsAsyncEnumerableCore<TResult>(Func<TContext, IQueryable<TResult>> query,
      [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            await foreach (var item in query(dbContext).AsAsyncEnumerable().WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                yield return item;
            }
        }
    }

    /// <inheritdoc/>
    public virtual async Task<TEntity> AddAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            dbContext.Set<TEntity>().Add(entity);

            await SaveChangesAsync(dbContext, cancellationToken).ConfigureAwait(false);

            return entity;
        }
    }

    /// <inheritdoc/>
    public virtual async Task<IEnumerable<TEntity>> AddRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        var validated = EntityUpdateHelper.ValidateEntityRange(entities, out var count);
        cancellationToken.ThrowIfCancellationRequested();
        if (count == 0)
        {
            return validated;
        }

        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            dbContext.Set<TEntity>().AddRange(validated);

            await SaveChangesAsync(dbContext, cancellationToken).ConfigureAwait(false);

            return validated;
        }
    }

    /// <summary>
    /// Updates the root <paramref name="entity"/> in the database using a fresh <typeparamref name="TContext"/> created
    /// and disposed for this call, without traversing navigation properties.
    /// <para>
    /// Marks only the root entity <see cref="EntityState.Modified"/> (<c>dbContext.Entry(entity).State = EntityState.Modified</c>);
    /// navigation properties and separate <c>OwnsOne</c> owned entity entries are not attached or modified. Because this
    /// repository creates a fresh <typeparamref name="TContext"/> per call, callers updating <c>OwnsOne</c> values or
    /// aggregate graphs should save through the <typeparamref name="TContext"/> that tracked the entity, migrate value
    /// objects to <c>ComplexProperty</c>, or call <c>dbContext.Set&lt;TEntity&gt;().Update(entity)</c>.
    /// </para>
    /// </summary>
    /// <param name="entity">The detached root entity to update.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while waiting for the task to complete.</param>
    /// <returns>The number of state entries written to the database.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="entity"/> is <see langword="null"/>.</exception>
    public virtual async Task<int> UpdateAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            EntityUpdateHelper.StageUpdate(dbContext, entity);

            var result = await SaveChangesAsync(dbContext, cancellationToken).ConfigureAwait(false);
            return result;
        }
    }

    /// <summary>
    /// Updates the given detached root <paramref name="entities"/> in the database using a fresh <typeparamref name="TContext"/>
    /// created and disposed for this call, without traversing navigation properties.
    /// <para>
    /// Marks only each root entity <see cref="EntityState.Modified"/> (<c>dbContext.Entry(entity).State = EntityState.Modified</c>);
    /// navigation properties and separate <c>OwnsOne</c> owned entity entries are not attached or modified. Because this
    /// repository creates a fresh <typeparamref name="TContext"/> per call, callers updating <c>OwnsOne</c> values or
    /// aggregate graphs should save through the <typeparamref name="TContext"/> that tracked the entities, migrate value
    /// objects to <c>ComplexProperty</c>, or call <c>dbContext.Set&lt;TEntity&gt;().UpdateRange(entities)</c>.
    /// </para>
    /// </summary>
    /// <param name="entities">The detached root entities to update.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while waiting for the task to complete.</param>
    /// <returns>The number of state entries written to the database.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="entities"/> is <see langword="null"/> or contains a <see langword="null"/> element.</exception>
    public virtual async Task<int> UpdateRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        var validated = EntityUpdateHelper.ValidateUpdateRange(entities);
        cancellationToken.ThrowIfCancellationRequested();
        if (validated.Count == 0)
        {
            return 0;
        }

        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            EntityUpdateHelper.StageUpdateRange(dbContext, validated);

            var result = await SaveChangesAsync(dbContext, cancellationToken).ConfigureAwait(false);
            return result;
        }
    }

    /// <inheritdoc/>
    public virtual async Task<int> DeleteAsync(TEntity entity, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entity);
        cancellationToken.ThrowIfCancellationRequested();
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            dbContext.Set<TEntity>().Remove(entity);

            var result = await SaveChangesAsync(dbContext, cancellationToken).ConfigureAwait(false);
            return result;
        }
    }

    /// <inheritdoc/>
    public virtual async Task<int> DeleteRangeAsync(IEnumerable<TEntity> entities, CancellationToken cancellationToken = default)
    {
        var validated = EntityUpdateHelper.ValidateEntityRange(entities, out var count);
        cancellationToken.ThrowIfCancellationRequested();
        if (count == 0)
        {
            return 0;
        }

        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            dbContext.Set<TEntity>().RemoveRange(validated);

            var result = await SaveChangesAsync(dbContext, cancellationToken).ConfigureAwait(false);
            return result;
        }
    }

    /// <inheritdoc/>
    public virtual async Task<int> DeleteRangeAsync(ISpecification<TEntity> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(DeleteRangeAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        cancellationToken.ThrowIfCancellationRequested();
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            var entities = await ApplySpecification(specification, dbContext).AsTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
            dbContext.Set<TEntity>().RemoveRange(entities);

            var result = await SaveChangesAsync(dbContext, cancellationToken).ConfigureAwait(false);
            return result;
        }
    }

    /// <summary>
    /// Deletes all entities of <typeparamref name="TEntity" /> that match the <paramref name="specification" /> directly
    /// in the database using a fresh <typeparamref name="TContext" /> created and disposed for this call, without loading
    /// entities into the change tracker.
    /// <para>
    /// Evaluates the full specification (including <c>Where</c>, <c>Search</c>, <c>OrderBy</c>, <c>Skip</c>, <c>Take</c>,
    /// <c>IgnoreQueryFilters</c>, and <c>TagWith</c>). Specifications defining a <c>PostProcessingAction</c> throw
    /// <see cref="NotSupportedException"/> before creating a context or executing SQL.
    /// </para>
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken" /> to observe while waiting for the task to complete.</param>
    /// <returns>
    /// A task that represents the asynchronous operation. The task result contains the total number of rows deleted in the database.
    /// </returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification" /> is <see langword="null" />.</exception>
    /// <exception cref="NotSupportedException">If <paramref name="specification" /> is a projection specification (<see cref="ISpecification{T, TResult}" />) or defines a <c>PostProcessingAction</c>.</exception>
    public virtual async Task<int> ExecuteDeleteAsync(ISpecification<TEntity> specification, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        PostProcessingGuard.EnsureNotSet(specification, nameof(ExecuteDeleteAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        cancellationToken.ThrowIfCancellationRequested();
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await ApplySpecification(specification, dbContext).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Updates all entities of <typeparamref name="TEntity" /> that match the <paramref name="specification" /> directly
    /// in the database using a fresh <typeparamref name="TContext" /> created and disposed for this call, without loading
    /// entities into the change tracker.
    /// <para>
    /// Evaluates the full specification (including <c>Where</c>, <c>Search</c>, <c>OrderBy</c>, <c>Skip</c>, <c>Take</c>,
    /// <c>IgnoreQueryFilters</c>, and <c>TagWith</c>). Specifications defining a <c>PostProcessingAction</c> throw
    /// <see cref="NotSupportedException"/> before creating a context or executing SQL.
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
        ISpecification<TEntity> specification,
        Action<UpdateSettersBuilder<TEntity>> setPropertyCalls,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(setPropertyCalls);
        PostProcessingGuard.EnsureNotSet(specification, nameof(ExecuteUpdateAsync));
        BulkSpecificationGuard.EnsureEntitySpecification(specification);
        cancellationToken.ThrowIfCancellationRequested();
        var dbContext = await DbContextFactory.CreateDbContextAsync(cancellationToken).ConfigureAwait(false);
        await using (dbContext.ConfigureAwait(false))
        {
            return await ApplySpecification(specification, dbContext).ExecuteUpdateAsync(setPropertyCalls, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Saves the changes a write method staged on <paramref name="dbContext"/>, the context it created for that call.
    /// <c>AddAsync</c>, <c>AddRangeAsync</c>, <c>UpdateAsync</c>, <c>UpdateRangeAsync</c>, <c>DeleteAsync</c>, and both
    /// <c>DeleteRangeAsync</c> overloads each call it once when they reach their save step, before disposing the context.
    /// <c>AddRangeAsync</c>, <c>UpdateRangeAsync</c>, and <c>DeleteRangeAsync(IEnumerable&lt;TEntity&gt;)</c> with no
    /// entities return without creating a context or calling this hook, and a failure while staging the
    /// changes disposes the context without calling it. <c>ExecuteDeleteAsync</c> and
    /// <c>ExecuteUpdateAsync</c> send their SQL directly and don't call it. Override it to run code around each save, such
    /// as auditing; an exception it throws reaches the write's caller, and the context is still disposed.
    /// <para>
    /// This repository has no unit of work: every write saves on its own context, so it doesn't implement
    /// <see cref="IUnitOfWork"/>. Use <see cref="RepositoryBase{T}"/> over a scoped context to commit several writes together.
    /// </para>
    /// </summary>
    /// <param name="dbContext">The context the write method created for this call.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to observe while waiting for the task to complete.</param>
    /// <returns>The number of state entries written to the database.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    protected virtual Task<int> SaveChangesAsync(TContext dbContext, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        return dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Gets the default page size and the page size limit that PagedListAsync uses. Override it to give this
    /// repository its own. The default is <see cref="PaginationSettings.Default"/>.
    /// </summary>
    protected virtual PaginationSettings PaginationSettings => PaginationSettings.Default;

    /// <summary>
    /// Filters the entities  of <typeparamref name="TEntity"/>, to those that match the encapsulated query logic of the
    /// <paramref name="specification"/>.
    /// </summary>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="dbContext">The DbContext instance.</param>
    /// <param name="stage">The evaluation stage controlling which partial evaluators participate.</param>
    /// <returns>The filtered entities as an <see cref="IQueryable{TEntity}">IQueryable&lt;TEntity&gt;</see>.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification"/> or <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    protected virtual IQueryable<TEntity> ApplySpecification(ISpecification<TEntity> specification, TContext dbContext, SpecificationEvaluationStage stage = SpecificationEvaluationStage.Full)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(dbContext);
        EntityFrameworkCore.SpecificationEvaluator.ThrowIfInvalidStage(stage);
        return SpecificationEvaluator.GetQuery(dbContext.Set<TEntity>().AsQueryable(), specification, stage);
    }

    /// <summary>
    /// Filters all entities of <typeparamref name="TEntity" />, that matches the encapsulated query logic of the
    /// <paramref name="specification"/>, from the database.
    /// <para>
    /// Projects each entity into a new form, being <typeparamref name="TResult" />.
    /// </para>
    /// </summary>
    /// <typeparam name="TResult">The type of the value returned by the projection.</typeparam>
    /// <param name="specification">The encapsulated query logic.</param>
    /// <param name="dbContext">The DbContext instance.</param>
    /// <returns>The filtered projected entities as an <see cref="IQueryable{TResult}">IQueryable&lt;TResult&gt;</see>.</returns>
    /// <exception cref="ArgumentNullException">If <paramref name="specification"/> or <paramref name="dbContext"/> is <see langword="null"/>.</exception>
    /// <remarks>
    /// Delegates directly to <see cref="ISpecificationEvaluator.GetQuery{T, TResult}(IQueryable{T}, ISpecification{T, TResult})"/>
    /// rather than calling the entity <see cref="ApplySpecification(ISpecification{TEntity}, TContext, SpecificationEvaluationStage)"/> overload.
    /// Subclasses that scope queries (for example, by tenant) across projected results should override both
    /// <c>ApplySpecification</c> overloads or override <see cref="EntityFrameworkCore.SpecificationEvaluator.GetQuery{T}(IQueryable{T}, ISpecification{T}, SpecificationEvaluationStage)"/>.
    /// </remarks>
    protected virtual IQueryable<TResult> ApplySpecification<TResult>(ISpecification<TEntity, TResult> specification, TContext dbContext)
    {
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(dbContext);
        return SpecificationEvaluator.GetQuery(dbContext.Set<TEntity>().AsQueryable(), specification);
    }
}
