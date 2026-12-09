// Negative compile-time checks for #181: ContextFactoryRepositoryBaseOfT<TEntity, TContext> was renamed to
// ContextFactoryRepositoryBase<TEntity, TContext>, and protected DbContextFactory / SpecificationEvaluator are get-only.
// ACCEPT-CODES: CS0200, CS0246
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;

namespace ContextFactoryCleanupCompileChecks;

public sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class CheckContext(DbContextOptions<CheckContext> options) : DbContext(options);

public sealed class ValidFactoryRepo(IDbContextFactory<CheckContext> factory)
    : ContextFactoryRepositoryBase<Country, CheckContext>(factory)
{
    public void TryMutateProtectedProperties(IDbContextFactory<CheckContext> otherFactory, ISpecificationEvaluator otherEvaluator)
    {
        DbContextFactory = otherFactory; // READONLY_DBCONTEXTFACTORY
        SpecificationEvaluator = otherEvaluator; // READONLY_SPECIFICATIONEVALUATOR
    }
}

public sealed class LegacyFactoryRepo(IDbContextFactory<CheckContext> factory) : ContextFactoryRepositoryBaseOfT<Country, CheckContext>(factory); // REMOVED_CONTEXTFACTORYREPOSITORYBASEOFT
