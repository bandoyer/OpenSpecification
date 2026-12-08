namespace OpenSpecification.EntityFrameworkCore;

internal static class EntityUpdateHelper
{
    internal static void StageUpdate<T>(DbContext dbContext, T entity) where T : class
    {
        ArgumentNullException.ThrowIfNull(entity);

        var entry = dbContext.Entry(entity);
        if (entry.State == EntityState.Detached)
        {
            entry.State = EntityState.Modified;
        }
        else if (!dbContext.ChangeTracker.AutoDetectChangesEnabled
            && entry.State is EntityState.Unchanged or EntityState.Modified)
        {
            entry.DetectChanges();
        }
    }

    internal static IReadOnlyList<T> ValidateUpdateRange<T>(IEnumerable<T> entities) where T : class
    {
        ArgumentNullException.ThrowIfNull(entities);

        if (entities is IReadOnlyList<T> readOnlyList)
        {
            for (var i = 0; i < readOnlyList.Count; i++)
            {
                if (readOnlyList[i] is null)
                {
                    throw new ArgumentNullException(nameof(entities), "The entities collection cannot contain null elements.");
                }
            }

            return readOnlyList;
        }

        var list = new List<T>();
        foreach (var entity in entities)
        {
            if (entity is null)
            {
                throw new ArgumentNullException(nameof(entities), "The entities collection cannot contain null elements.");
            }

            list.Add(entity);
        }

        return list;
    }

    internal static void StageUpdateRange<T>(DbContext dbContext, IReadOnlyList<T> entities) where T : class
    {
        if (entities.Count > 1 && dbContext.ChangeTracker.AutoDetectChangesEnabled)
        {
            dbContext.ChangeTracker.DetectChanges();
            dbContext.ChangeTracker.AutoDetectChangesEnabled = false;
            try
            {
                for (var i = 0; i < entities.Count; i++)
                {
                    var entry = dbContext.Entry(entities[i]);
                    if (entry.State == EntityState.Detached)
                    {
                        entry.State = EntityState.Modified;
                    }
                }
            }
            finally
            {
                dbContext.ChangeTracker.AutoDetectChangesEnabled = true;
            }

            return;
        }

        for (var i = 0; i < entities.Count; i++)
        {
            StageUpdate(dbContext, entities[i]);
        }
    }
}
