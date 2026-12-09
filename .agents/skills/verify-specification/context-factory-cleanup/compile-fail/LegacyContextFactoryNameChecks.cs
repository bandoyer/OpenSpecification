// Declaration-level compile-failure check for #181: ContextFactoryRepositoryBaseOfT<TEntity, TContext> was renamed
// to ContextFactoryRepositoryBase<TEntity, TContext>.
// ACCEPT-CODES: CS0246
using Microsoft.EntityFrameworkCore;
using OpenSpecification.EntityFrameworkCore;

namespace ContextFactoryCleanupCompileChecks;

public sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class CheckContext(DbContextOptions<CheckContext> options) : DbContext(options);

public sealed class ValidFactoryRepo(IDbContextFactory<CheckContext> factory)
    : ContextFactoryRepositoryBase<Country, CheckContext>(factory);

public sealed class LegacyFactoryRepo(IDbContextFactory<CheckContext> factory) : ContextFactoryRepositoryBaseOfT<Country, CheckContext>(factory); // REMOVED_CONTEXTFACTORYREPOSITORYBASEOFT
