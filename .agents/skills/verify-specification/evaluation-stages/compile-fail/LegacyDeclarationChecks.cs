// Declaration-level compile-failure checks proving removed v10 ApplySpecification(..., bool) overrides and
// IEvaluator/IInMemoryEvaluator implementations without AppliesTo fail to compile on v11 (#126).
// ACCEPT-CODES: CS0115, CS0535
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;

namespace EvaluationStagesCompileChecks;

public sealed class DeclItem
{
    public int Id { get; set; }
}

public sealed class CheckContext(DbContextOptions<CheckContext> options) : DbContext(options);

public sealed class LegacyRepo(CheckContext context) : RepositoryBase<DeclItem>(context)
{
    protected override IQueryable<DeclItem> ApplySpecification(ISpecification<DeclItem> specification, bool evaluateCriteriaOnly = false) // LEGACY_APPLYSPEC_BOOL_REPO
        => base.ApplySpecification(specification);
}

public sealed class LegacyFactoryRepo(IDbContextFactory<CheckContext> factory) : ContextFactoryRepositoryBaseOfT<DeclItem, CheckContext>(factory)
{
    protected override IQueryable<DeclItem> ApplySpecification(ISpecification<DeclItem> specification, CheckContext dbContext, bool evaluateCriteriaOnly = false) // LEGACY_APPLYSPEC_BOOL_FACTORY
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
