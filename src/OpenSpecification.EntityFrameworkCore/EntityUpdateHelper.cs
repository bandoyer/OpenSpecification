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
            MarkOwnedReferencesModified(entry);
        }
        else if (!dbContext.ChangeTracker.AutoDetectChangesEnabled
            && entry.State is EntityState.Unchanged or EntityState.Modified)
        {
            entry.DetectChanges();
            DetectChangesOnOwnedReferences(entry);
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
        for (var i = 0; i < entities.Count; i++)
        {
            StageUpdate(dbContext, entities[i]);
        }
    }

    private static void MarkOwnedReferencesModified(EntityEntry entry)
    {
        foreach (var reference in entry.References)
        {
            if (!reference.Metadata.TargetEntityType.IsOwned())
            {
                continue;
            }

            if (reference.TargetEntry is { State: EntityState.Detached } ownedEntry)
            {
                ownedEntry.State = EntityState.Modified;
                MarkOwnedReferencesModified(ownedEntry);
            }
        }
    }

    private static void DetectChangesOnOwnedReferences(EntityEntry entry)
    {
        foreach (var reference in entry.References)
        {
            if (!reference.Metadata.TargetEntityType.IsOwned())
            {
                continue;
            }

            if (reference.TargetEntry is { State: EntityState.Unchanged or EntityState.Modified } ownedEntry)
            {
                ownedEntry.DetectChanges();
                DetectChangesOnOwnedReferences(ownedEntry);
            }
        }
    }
}
