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

        var startIndex = 0;
        var allTracked = false;

        dbContext.ChangeTracker.AutoDetectChangesEnabled = false;
        try
        {
            var first = dbContext.Entry(entities[0]);
            if (first.State == EntityState.Detached)
            {
                first.State = EntityState.Modified;
                startIndex = 1;
                while (startIndex < entities.Count)
                {
                    var next = dbContext.Entry(entities[startIndex]);
                    if (next.State != EntityState.Detached)
                    {
                        break;
                    }

                    next.State = EntityState.Modified;
                    startIndex++;
                }
            }
            else
            {
                var i = 1;
                while (i < entities.Count && dbContext.Entry(entities[i]).State != EntityState.Detached)
                {
                    i++;
                }

                if (i == entities.Count)
                {
                    allTracked = true;
                    startIndex = entities.Count;
                }
            }
        }
        finally
        {
            dbContext.ChangeTracker.AutoDetectChangesEnabled = true;
        }

        if (allTracked)
        {
            dbContext.ChangeTracker.DetectChanges();
            return;
        }

        for (var i = startIndex; i < entities.Count; i++)
        {
            StageUpdate(dbContext, entities[i]);
        }
    }
}
