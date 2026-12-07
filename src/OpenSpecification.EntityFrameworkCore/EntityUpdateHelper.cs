using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;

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
            MarkRootRowOwnedReferencesModified(entry, entry.Metadata, visited: null);
        }
        else if (!dbContext.ChangeTracker.AutoDetectChangesEnabled
            && entry.State is EntityState.Unchanged or EntityState.Modified)
        {
            entry.DetectChanges();
            DetectChangesOnOwnedReferences(entry, visited: null);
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

    private static void MarkRootRowOwnedReferencesModified(
        EntityEntry entry,
        IEntityType rootType,
        HashSet<object>? visited)
    {
        foreach (var reference in entry.References)
        {
            if (reference.Metadata is not INavigation navigation
                || navigation.IsOnDependent
                || !navigation.TargetEntityType.IsOwned()
                || !SharesRootRow(rootType, navigation.TargetEntityType))
            {
                continue;
            }

            if (reference.TargetEntry is { State: EntityState.Detached } ownedEntry)
            {
                visited ??= CreateVisitedSet(entry.Entity);
                if (!visited.Add(ownedEntry.Entity))
                {
                    continue;
                }

                ownedEntry.State = EntityState.Modified;
                MarkRootRowOwnedReferencesModified(ownedEntry, rootType, visited);
            }
        }
    }

    private static void DetectChangesOnOwnedReferences(EntityEntry entry, HashSet<object>? visited)
    {
        foreach (var reference in entry.References)
        {
            if (reference.Metadata is not INavigation navigation
                || navigation.IsOnDependent
                || !navigation.TargetEntityType.IsOwned())
            {
                continue;
            }

            if (reference.TargetEntry is { State: EntityState.Unchanged or EntityState.Modified } ownedEntry)
            {
                visited ??= CreateVisitedSet(entry.Entity);
                if (!visited.Add(ownedEntry.Entity))
                {
                    continue;
                }

                ownedEntry.DetectChanges();
                DetectChangesOnOwnedReferences(ownedEntry, visited);
            }
        }
    }

    private static bool SharesRootRow(IEntityType rootType, IEntityType ownedType)
    {
        if (ownedType.IsMappedToJson())
        {
            return true;
        }

        return string.Equals(ownedType.GetTableName(), rootType.GetTableName(), StringComparison.Ordinal)
            && string.Equals(ownedType.GetSchema(), rootType.GetSchema(), StringComparison.Ordinal);
    }

    private static HashSet<object> CreateVisitedSet(object rootEntity)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance) { rootEntity };
        return visited;
    }
}
