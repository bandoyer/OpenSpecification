// Method-body compile-failure checks for #181: protected DbContextFactory and SpecificationEvaluator are get-only.
// ACCEPT-CODES: CS0200
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;

namespace ContextFactoryCleanupReadOnlyChecks;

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
