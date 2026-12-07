// Compile-failure checks proving removed v10 bool evaluateCriteriaOnly and IEvaluator.IsCriteriaEvaluator APIs
// fail to compile on v11 (#126). Copy into a dedicated EF Core consumer; expect build: exit 1 with errors on all
// five marked lines.
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;

namespace EvaluationStagesCompileChecks;

public sealed class Item
{
    public int Id { get; set; }
}

public sealed class CheckContext(DbContextOptions<CheckContext> options) : DbContext(options);

public static class LegacyCallSites
{
    public static IQueryable<Item> UseRemovedBoolArg(IQueryable<Item> query, ISpecification<Item> spec)
        => SpecificationEvaluator.Default.GetQuery(query, spec, evaluateCriteriaOnly: true); // LEGACY_GETQUERY_BOOL
}

public sealed class LegacyRepo(CheckContext context) : RepositoryBase<Item>(context)
{
    protected override IQueryable<Item> ApplySpecification(ISpecification<Item> specification, bool evaluateCriteriaOnly = false) // LEGACY_APPLYSPEC_BOOL_REPO
        => base.ApplySpecification(specification);
}

public sealed class LegacyFactoryRepo(IDbContextFactory<CheckContext> factory) : ContextFactoryRepositoryBaseOfT<Item, CheckContext>(factory)
{
    protected override IQueryable<Item> ApplySpecification(ISpecification<Item> specification, CheckContext dbContext, bool evaluateCriteriaOnly = false) // LEGACY_APPLYSPEC_BOOL_FACTORY
        => base.ApplySpecification(specification, dbContext);
}

public sealed class LegacyCustomEvaluator : IEvaluator // LEGACY_ISCRITERIAEVALUATOR
{
    public bool IsCriteriaEvaluator => true;
    public IQueryable<T> GetQuery<T>(IQueryable<T> query, ISpecification<T> specification) where T : class => query;
}

public sealed class LegacyInMemoryEvaluator : IInMemoryEvaluator // MISSING_INMEMORY_APPLIESTO
{
    public IEnumerable<T> Evaluate<T>(IEnumerable<T> query, ISpecification<T> specification) => query;
}
