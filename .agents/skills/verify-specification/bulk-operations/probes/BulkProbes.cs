// Compile-only probe for #73: with OpenSpecification.EntityFrameworkCore in scope, DbSet<T>.ExecuteDeleteAsync(default)
// binds to the specification overload and raises CS8625 under nullable, matching CountAsync/FirstOrDefaultAsync.
using OpenSpecification.EntityFrameworkCore;

static class BulkProbes
{
    static async Task PassDefault(BulkContext db)
    {
        _ = await db.Items.ExecuteDeleteAsync(default); // PROBE efcore-dbset-execute-delete-default: CS8625
    }
}
