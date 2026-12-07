// Compile-only probes for #127: with OpenSpecification.EntityFrameworkCore in scope,
// DbSet<T>.SingleOrDefaultAsync(default) and SingleOrDefaultAsync(null) bind to the
// ISpecification<T> overload and raise CS8625 under nullable.
using OpenSpecification.EntityFrameworkCore;

static class SingleOrDefaultProbes
{
    static async Task PassDefaultOrNull(RemovalsContext db)
    {
        _ = await db.Items.SingleOrDefaultAsync(default); // PROBE efcore-dbset-single-default: CS8625
        _ = await db.Items.SingleOrDefaultAsync(null); // PROBE efcore-dbset-single-null: CS8625
    }
}
