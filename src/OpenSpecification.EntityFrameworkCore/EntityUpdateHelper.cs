using Microsoft.EntityFrameworkCore.ChangeTracking;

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
        if (entities.Count == 0)
        {
            return;
        }

        if (!dbContext.ChangeTracker.AutoDetectChangesEnabled || entities.Count == 1)
        {
            for (var i = 0; i < entities.Count; i++)
            {
                StageUpdate(dbContext, entities[i]);
            }

            return;
        }

        var index = 0;
        while (index < entities.Count)
        {
            EntityEntry<T>? singleTracked = null;
            var runLength = 0;

            dbContext.ChangeTracker.AutoDetectChangesEnabled = false;
            try
            {
                var first = dbContext.Entry(entities[index]);
                if (first.State == EntityState.Detached)
                {
                    first.State = EntityState.Modified;
                    index++;
                    while (index < entities.Count)
                    {
                        var next = dbContext.Entry(entities[index]);
                        if (next.State != EntityState.Detached)
                        {
                            break;
                        }

                        next.State = EntityState.Modified;
                        index++;
                    }
                }
                else
                {
                    singleTracked = first;
                    runLength = 1;
                    index++;
                    while (index < entities.Count && dbContext.Entry(entities[index]).State != EntityState.Detached)
                    {
                        runLength++;
                        index++;
                    }
                }
            }
            finally
            {
                dbContext.ChangeTracker.AutoDetectChangesEnabled = true;
            }

            if (runLength == 1)
            {
                if (singleTracked!.State is EntityState.Unchanged or EntityState.Modified)
                {
                    singleTracked.DetectChanges();
                }
            }
            else if (runLength > 1)
            {
                dbContext.ChangeTracker.DetectChanges();
            }
        }
    }
}
