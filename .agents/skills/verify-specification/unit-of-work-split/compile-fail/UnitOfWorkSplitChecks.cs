// Negative compile-time checks for #128: IRepositoryBase<T> no longer has SaveChangesAsync, the context-factory
// repository is not an IUnitOfWork and keeps its per-call save helper protected, and EFRepositoryFactory /
// IRepositoryFactory are removed. Unmarked lines show the v11 shapes that still compile.
// ACCEPT-CODES: CS0029, CS0122, CS0246, CS0266, CS1061, CS1501, CS1503, CS7036
using Microsoft.EntityFrameworkCore;
using OpenSpecification;
using OpenSpecification.EntityFrameworkCore;

namespace UnitOfWorkSplitCompileChecks;

public sealed class Country
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class CheckContext(DbContextOptions<CheckContext> options) : DbContext(options);

public sealed class ScopedRepo(CheckContext context) : RepositoryBase<Country>(context);

public sealed class FactoryRepo(IDbContextFactory<CheckContext> factory) : ContextFactoryRepositoryBaseOfT<Country, CheckContext>(factory);

public interface IRepository<T> : IRepositoryBase<T>, IUnitOfWork where T : class;

public static class UnitOfWorkSplitChecks
{
    public static async Task InvalidCalls(ScopedRepo scoped, FactoryRepo factoryRepo, CheckContext context)
    {
        IRepositoryBase<Country> repository = scoped;
        IRepositoryBase<Country> fromFactory = factoryRepo;
        IUnitOfWork unitOfWork = scoped;
        _ = await unitOfWork.SaveChangesAsync();
        _ = await scoped.SaveChangesAsync();

        _ = await repository.SaveChangesAsync(); // IREPOSITORYBASE_SAVECHANGES
        _ = await fromFactory.SaveChangesAsync(CancellationToken.None); // FACTORY_AS_IREPOSITORYBASE_SAVECHANGES
        IUnitOfWork factoryUnitOfWork = factoryRepo; // FACTORY_AS_IUNITOFWORK
        _ = await factoryRepo.SaveChangesAsync(context); // FACTORY_PROTECTED_SAVE_HELPER
        _ = await factoryRepo.SaveChangesAsync(CancellationToken.None); // FACTORY_NO_SAVECHANGES_TOKEN
        _ = typeof(EFRepositoryFactory<IRepositoryBase<Country>, ScopedRepo, CheckContext>); // EFREPOSITORYFACTORY_REMOVED
        _ = typeof(IRepositoryFactory<IRepositoryBase<Country>>); // IREPOSITORYFACTORY_REMOVED
    }
}
