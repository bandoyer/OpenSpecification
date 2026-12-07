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
            MarkRootTableOwnedReferencesModified(entry, GetRootTables(entry.Metadata), visited: null);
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

    private static void MarkRootTableOwnedReferencesModified(
        EntityEntry entry,
        HashSet<ITable>? rootTables,
        HashSet<object>? visited)
    {
        foreach (var reference in entry.References)
        {
            if (reference.Metadata is not INavigation navigation
                || navigation.IsOnDependent
                || !navigation.TargetEntityType.IsOwned())
            {
                continue;
            }

            var targetType = navigation.TargetEntityType;
            var overlap = ClassifyOwnedTableOverlap(entry.Metadata, targetType, rootTables);
            if (overlap == OwnedTableOverlap.None)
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

                if (overlap == OwnedTableOverlap.All)
                {
                    ownedEntry.State = EntityState.Modified;
                }
                else
                {
                    ownedEntry.State = EntityState.Unchanged;
                    foreach (var propertyEntry in ownedEntry.Properties)
                    {
                        var property = propertyEntry.Metadata;
                        if (!property.IsPrimaryKey() && MapsOnlyToRootTables(property, rootTables!))
                        {
                            propertyEntry.IsModified = true;
                        }
                    }
                }

                MarkRootTableOwnedReferencesModified(ownedEntry, rootTables, visited);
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

    private static HashSet<ITable>? GetRootTables(IEntityType rootType)
    {
        HashSet<ITable>? tables = null;
        foreach (var mapping in rootType.GetTableMappings())
        {
            tables ??= [];
            tables.Add(mapping.Table);
        }

        return tables;
    }

    private static OwnedTableOverlap ClassifyOwnedTableOverlap(
        IEntityType ownerType,
        IEntityType ownedType,
        HashSet<ITable>? rootTables)
    {
        if (rootTables is null)
        {
            return OwnedTableOverlap.All;
        }

        if (ownedType.IsMappedToJson())
        {
            if (ownerType.IsMappedToJson())
            {
                return OwnedTableOverlap.All;
            }

            var jsonTableName = ownedType.GetTableName();
            if (jsonTableName is null)
            {
                return OwnedTableOverlap.All;
            }

            var jsonSchema = ownedType.GetSchema();
            foreach (var table in rootTables)
            {
                if (string.Equals(table.Name, jsonTableName, StringComparison.Ordinal)
                    && string.Equals(table.Schema, jsonSchema, StringComparison.Ordinal))
                {
                    return OwnedTableOverlap.All;
                }
            }

            return OwnedTableOverlap.None;
        }

        var anyInRoot = false;
        var allInRoot = true;
        var hasMappings = false;

        foreach (var mapping in ownedType.GetTableMappings())
        {
            hasMappings = true;
            if (rootTables.Contains(mapping.Table))
            {
                anyInRoot = true;
            }
            else
            {
                allInRoot = false;
            }
        }

        if (!hasMappings || !anyInRoot)
        {
            return OwnedTableOverlap.None;
        }

        return allInRoot ? OwnedTableOverlap.All : OwnedTableOverlap.Partial;
    }

    private static bool MapsOnlyToRootTables(IProperty property, HashSet<ITable> rootTables)
    {
        var hasMapping = false;
        foreach (var columnMapping in property.GetTableColumnMappings())
        {
            hasMapping = true;
            if (!rootTables.Contains(columnMapping.TableMapping.Table))
            {
                return false;
            }
        }

        return hasMapping;
    }

    private static HashSet<object> CreateVisitedSet(object rootEntity)
    {
        return new HashSet<object>(ReferenceEqualityComparer.Instance) { rootEntity };
    }

    private enum OwnedTableOverlap
    {
        None,
        Partial,
        All,
    }
}
