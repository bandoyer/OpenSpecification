// Negative compile-time checks for #84: IDistinctSpecification and IIgnoredQueryFiltersSpecification are removed, and
// a custom ISpecification<T>, ISpecification<T, TResult>, IInMemorySpecificationEvaluator, IReadRepositoryBase<T> or
// IRepositoryBase<T> written to the 10.x shape no longer compiles. Unmarked lines show the v11 shapes and calls that do.
// ACCEPT-CODES: CS0246, CS0535, CS0738
using System.Linq.Expressions;
using OpenSpecification;
using OpenSpecification.Paging;

namespace InterfaceConsolidationCompileChecks;

public sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

// The 10.x ISpecification<T> members, without the interface.
public abstract class LegacySpecBase<T>
{
    public virtual Dictionary<string, object> Items => throw new NotImplementedException();
    public virtual IEnumerable<WhereExpressionInfo<T>> WhereExpressions => throw new NotImplementedException();
    public virtual IEnumerable<OrderExpressionInfo<T>> OrderExpressions => throw new NotImplementedException();
    public virtual IEnumerable<IncludeExpressionInfo<T>> IncludeExpressions => throw new NotImplementedException();
    public virtual IEnumerable<string> IncludeStrings => throw new NotImplementedException();
    public virtual IEnumerable<SearchExpressionInfo<T>> SearchCriterias => throw new NotImplementedException();
    public virtual int Take => throw new NotImplementedException();
    public virtual int Skip => throw new NotImplementedException();
    public virtual Func<IEnumerable<T>, IEnumerable<T>>? PostProcessingAction => throw new NotImplementedException();
    public virtual IEnumerable<string> QueryTags => throw new NotImplementedException();
    public virtual bool AsTracking => throw new NotImplementedException();
    public virtual bool AsNoTracking => throw new NotImplementedException();
    public virtual bool AsSplitQuery => throw new NotImplementedException();
    public virtual bool AsNoTrackingWithIdentityResolution => throw new NotImplementedException();
    public virtual bool IgnoreQueryFilters => throw new NotImplementedException();
    public virtual bool IgnoreAutoIncludes => throw new NotImplementedException();
    public virtual IEnumerable<T> Evaluate(IEnumerable<T> entities) => throw new NotImplementedException();
    public virtual bool IsSatisfiedBy(T entity) => throw new NotImplementedException();
}

// The v11 ISpecification<T> shape compiles.
public abstract class ModernSpecBase<T> : LegacySpecBase<T>, ISpecification<T>
{
    public virtual bool IsDistinct => throw new NotImplementedException();
    public virtual IEnumerable<string> IgnoredQueryFilters => throw new NotImplementedException();
    public virtual PagedResult<T> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter) => throw new NotImplementedException();
    public virtual PagedResult<T> EvaluatePaged(IEnumerable<T> entities, IPagingFilter filter, PaginationSettings settings) => throw new NotImplementedException();
}

public abstract class LegacyCustomSpec : LegacySpecBase<Country>, ISpecification<Country> { } // LEGACY_ISPECIFICATION_MISSING_NEW_MEMBERS

public abstract class LegacyProjectionSpec : ModernSpecBase<Country>, ISpecification<Country, string> // LEGACY_PROJECTION_MISSING_NEW_MEMBERS
{
    public abstract Expression<Func<Country, string>>? Selector { get; }
    public abstract Expression<Func<Country, IEnumerable<string>>>? SelectorMany { get; }
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Country, string>.PostProcessingAction => null;
    public abstract new IEnumerable<string> Evaluate(IEnumerable<Country> entities);
}

// The v11 ISpecification<T, TResult> shape compiles.
public abstract class ModernProjectionSpec : ModernSpecBase<Country>, ISpecification<Country, string>
{
    public abstract Expression<Func<Country, string>>? Selector { get; }
    public abstract Expression<Func<Country, IEnumerable<string>>>? SelectorMany { get; }
    Func<IEnumerable<string>, IEnumerable<string>>? ISpecification<Country, string>.PostProcessingAction => null;
    public abstract IEnumerable<OrderExpressionInfo<string>> ResultOrderExpressions { get; }
    public abstract int ResultSkip { get; }
    public abstract int ResultTake { get; }
    public abstract bool IsGrouped { get; }
    public abstract new IEnumerable<string> Evaluate(IEnumerable<Country> entities);
    public abstract new PagedResult<string> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter);
    public abstract new PagedResult<string> EvaluatePaged(IEnumerable<Country> entities, IPagingFilter filter, PaginationSettings settings);
}

public abstract class LegacyEvaluator : IInMemorySpecificationEvaluator // LEGACY_EVALUATOR_MISSING_EVALUATEPAGED
{
    public abstract IEnumerable<TResult> Evaluate<T, TResult>(IEnumerable<T> source, ISpecification<T, TResult> specification);
    public abstract IEnumerable<T> Evaluate<T>(IEnumerable<T> source, ISpecification<T> specification);
}

public abstract class LegacyReadRepository : LegacyReadRepositoryMembers, IReadRepositoryBase<Country> { } // LEGACY_READ_REPOSITORY_MISSING_NEW_MEMBERS

// The v11 IReadRepositoryBase<T> shape compiles.
public abstract class ModernReadRepository : LegacyReadRepositoryMembers, IReadRepositoryBase<Country>
{
    public abstract Task<int> CountAsync<TResult>(ISpecification<Country, TResult> specification, CancellationToken cancellationToken = default);
    public abstract Task<bool> AnyAsync<TResult>(ISpecification<Country, TResult> specification, CancellationToken cancellationToken = default);
    public abstract Task<PagedResult<Country>> PagedListAsync(ISpecification<Country> specification, IPagingFilter filter, CancellationToken cancellationToken = default);
    public abstract Task<PagedResult<TResult>> PagedListAsync<TResult>(ISpecification<Country, TResult> specification, IPagingFilter filter, CancellationToken cancellationToken = default);
}

// The 10.x IReadRepositoryBase<T> members, without the interface.
public abstract class LegacyReadRepositoryMembers
{
    public abstract Task<Country?> GetByIdAsync<TId>(TId id, CancellationToken cancellationToken = default) where TId : notnull;
    public abstract Task<Country?> FirstOrDefaultAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default);
    public abstract Task<TResult?> FirstOrDefaultAsync<TResult>(ISpecification<Country, TResult> specification, CancellationToken cancellationToken = default);
    public abstract Task<Country?> SingleOrDefaultAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default);
    public abstract Task<TResult?> SingleOrDefaultAsync<TResult>(ISpecification<Country, TResult> specification, CancellationToken cancellationToken = default);
    public abstract Task<List<Country>> ListAsync(CancellationToken cancellationToken = default);
    public abstract Task<List<Country>> ListAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default);
    public abstract Task<List<TResult>> ListAsync<TResult>(ISpecification<Country, TResult> specification, CancellationToken cancellationToken = default);
    public abstract Task<int> CountAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default);
    public abstract Task<int> CountAsync(CancellationToken cancellationToken = default);
    public abstract Task<bool> AnyAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default);
    public abstract Task<bool> AnyAsync(CancellationToken cancellationToken = default);
    public abstract IAsyncEnumerable<Country> AsAsyncEnumerable(ISpecification<Country> specification);
    public abstract IAsyncEnumerable<TResult> AsAsyncEnumerable<TResult>(ISpecification<Country, TResult> specification);
}

public abstract class LegacyWriteRepository : LegacyWriteRepositoryMembers, IRepositoryBase<Country> { } // LEGACY_REPOSITORY_MISSING_EXECUTEDELETE

// The v11 IRepositoryBase<T> shape compiles.
public abstract class ModernWriteRepository : LegacyWriteRepositoryMembers, IRepositoryBase<Country>
{
    public abstract Task<int> ExecuteDeleteAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default);
}

public abstract class LegacyWriteRepositoryMembers : ModernReadRepository
{
    public abstract Task<Country> AddAsync(Country entity, CancellationToken cancellationToken = default);
    public abstract Task<IEnumerable<Country>> AddRangeAsync(IEnumerable<Country> entities, CancellationToken cancellationToken = default);
    public abstract Task<int> UpdateAsync(Country entity, CancellationToken cancellationToken = default);
    public abstract Task<int> UpdateRangeAsync(IEnumerable<Country> entities, CancellationToken cancellationToken = default);
    public abstract Task<int> DeleteAsync(Country entity, CancellationToken cancellationToken = default);
    public abstract Task<int> DeleteRangeAsync(IEnumerable<Country> entities, CancellationToken cancellationToken = default);
    public abstract Task<int> DeleteRangeAsync(ISpecification<Country> specification, CancellationToken cancellationToken = default);
}

public static class InterfaceConsolidationChecks
{
    public static async Task Calls(IRepositoryBase<Country> repository, IInMemorySpecificationEvaluator evaluator, List<Country> countries)
    {
        IReadRepositoryBase<Country> read = repository;
        var filter = new PagingFilter { Page = 1, PageSize = 10 };

        var entity = new Specification<Country>();
        entity.Query.Distinct().IgnoreQueryFilters("Tenant");
        var projection = new Specification<Country, string>();
        projection.Query.Select(c => c.Name).OrderBy(n => n);

        ISpecification<Country> entityInterface = entity;
        ISpecification<Country, string> projectionInterface = projection;
        bool isDistinct = entityInterface.IsDistinct;
        IEnumerable<string> ignored = entityInterface.IgnoredQueryFilters;
        IEnumerable<OrderExpressionInfo<string>> resultOrders = projectionInterface.ResultOrderExpressions;
        int resultSkip = projectionInterface.ResultSkip;
        int resultTake = projectionInterface.ResultTake;
        bool isGrouped = projectionInterface.IsGrouped;

        PagedResult<Country> entityPage = await read.PagedListAsync(entity, filter);
        PagedResult<string> projectionPage = await read.PagedListAsync(projection, filter);
        int projectedCount = await read.CountAsync(projection);
        bool projectedAny = await read.AnyAsync(projection);
        int deleted = await repository.ExecuteDeleteAsync(entity);

        PagedResult<Country> inMemoryEntityPage = entityInterface.EvaluatePaged(countries, filter);
        PagedResult<Country> inMemoryEntitySettingsPage = entityInterface.EvaluatePaged(countries, filter, PaginationSettings.Default);
        PagedResult<string> inMemoryProjectionPage = projectionInterface.EvaluatePaged(countries, filter);
        PagedResult<string> inMemoryProjectionSettingsPage = projectionInterface.EvaluatePaged(countries, filter, PaginationSettings.Default);
        PagedResult<Country> evaluatorEntityPage = evaluator.EvaluatePaged(countries, entityInterface, filter);
        PagedResult<Country> evaluatorEntitySettingsPage = evaluator.EvaluatePaged(countries, entityInterface, filter, PaginationSettings.Default);
        PagedResult<string> evaluatorProjectionPage = evaluator.EvaluatePaged(countries, projectionInterface, filter);
        PagedResult<string> evaluatorProjectionSettingsPage = evaluator.EvaluatePaged(countries, projectionInterface, filter, PaginationSettings.Default);
    }
}

// Field types are bound with the declarations, so these lines report CS0246 even beside the CS0535 lines above (the
// compiler skips method bodies once declarations have errors).
public static class RemovedSideInterfaces
{
    public static IDistinctSpecification? Distinct; // IDISTINCTSPECIFICATION_REMOVED
    public static IIgnoredQueryFiltersSpecification? IgnoredFilters; // IIGNOREDQUERYFILTERSSPECIFICATION_REMOVED
}
