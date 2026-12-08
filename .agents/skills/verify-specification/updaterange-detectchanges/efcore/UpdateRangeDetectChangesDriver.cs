// Self-checking EF Core verification driver for #179:
// 1. UpdateRangeAsync fast-paths homogeneous multi-entity batches with AutoDetectChangesEnabled = true:
//    all-detached batches (and leading detached prefixes) stage root-only under AutoDetectChangesEnabled = false
//    (0 DetectChanges, 0 HashSet allocations), all-tracked batches run ChangeTracker.DetectChanges() once after
//    restoring AutoDetectChangesEnabled = true, and mixed tracked+detached batches fall back to exact per-item StageUpdate.
// 2. Preserves root-only detached updates (including detached roots reachable from tracked navigations — both all-detached
//    and tracked-prefix mixed batches — without overwriting stale grandchildren/navigations, client-set key detached parent
//    before tracked child with or without leading tracked entities, and inline ComplexProperty vs separate OwnsOne boundary),
//    call-time change detection (mixed-batch reparenting, held EntityEntry state, Added parents with newly appended children,
//    disabling AutoDetectChangesEnabled before deferred SaveChangesAsync), linear interleaved mixed-batch scaling, tracked
//    partial updates, unchanged 0-SQL, Added state, AutoDetectChangesEnabled = false per-entry detection without global
//    DetectChanges(), try/finally restoration on duplicate-key InvalidOperationException, and eager ArgumentNullException.
using System.ComponentModel.DataAnnotations.Schema;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using OpenSpecification.EntityFrameworkCore;

var connectionString = Environment.GetEnvironmentVariable("SPECIFICATION_TEST_SQL_SERVER")
    ?? "Server=localhost,1433;User ID=sa;Password=P@ssword1;TrustServerCertificate=True;Encrypt=False;";
var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString)
{
    InitialCatalog = "VerifySpecificationUpdateRangeDetectChangesEFCore",
};

var sqlCapture = new SqlCaptureInterceptor();
var options = new DbContextOptionsBuilder<UpdateRangeDbContext>()
    .UseSqlServer(builder.ConnectionString)
    .AddInterceptors(sqlCapture)
    .Options;

var failures = new List<string>();

await using (var setup = new UpdateRangeDbContext(options))
{
    await setup.Database.EnsureDeletedAsync();
    await setup.Database.EnsureCreatedAsync();
}

try
{
    await VerifySharedPrincipalDeferredAsync();
    await VerifySharedPrincipalAutoSaveAsync();
    await VerifyFlatTrackedNoDoubleDetectAsync();
    await VerifyDetachedRepoAndFactoryAsync();
    await VerifyMixedStatesBatchAsync();
    await VerifyMixedReparentingPreservedAsync();
    await VerifyDetachedReachableGrandchildProtectedAsync();
    await VerifyDetachedNewParentBeforeTrackedChildAsync();
    await VerifyTrackedPrefixBeforeDetachedProtectedAsync();
    await VerifyAddedParentNewChildDetectedAsync();
    await VerifyInterleavedMixedLinearAsync();
    await VerifyDeferredDisableAutoDetectPersistsAsync();
    await VerifyAutoDetectFalsePreservedAsync();
    await VerifyDuplicateKeyRestoresFlagAsync();
    await VerifyNullElementEagerAsync();
}
finally
{
    await using var teardown = new UpdateRangeDbContext(options);
    await teardown.Database.EnsureDeletedAsync();
}

if (failures.Count > 0)
{
    Console.Error.WriteLine($"FAILURES ({failures.Count}):");
    foreach (var f in failures)
    {
        Console.Error.WriteLine($"  - {f}");
    }
    return 1;
}

Console.WriteLine("ALL CHECKS PASSED");
return 0;

void CheckCondition(string label, bool condition, string detail)
{
    Console.WriteLine($"{label}: {(condition ? "ok" : "FAIL")} ({detail})");
    if (!condition)
    {
        failures.Add($"{label}: {detail}");
    }
}

async Task ResetAsync()
{
    await using var db = new UpdateRangeDbContext(options);
    db.Stores.RemoveRange(db.Stores);
    db.Companies.RemoveRange(db.Companies);
    db.Depots.RemoveRange(db.Depots);
    db.Nodes.RemoveRange(db.Nodes);
    db.IdentityNodes.RemoveRange(db.IdentityNodes);
    await db.SaveChangesAsync();
}

async Task VerifySharedPrincipalDeferredAsync()
{
    await ResetAsync();
    int companyId;
    await using (var seed = new UpdateRangeDbContext(options))
    {
        var co = new Company { Name = "Acme" };
        for (var i = 1; i <= 20; i++)
        {
            co.Stores.Add(new Store { Name = $"S{i}", City = $"City{i}" });
        }
        seed.Companies.Add(co);
        await seed.SaveChangesAsync();
        companyId = co.Id;
    }

    await using var db = new UpdateRangeDbContext(options);
    var repo = new DeferredStoreRepository(db);
    var company = await db.Companies.Include(c => c.Stores).SingleAsync(c => c.Id == companyId);
    var stores = company.Stores.OrderBy(s => s.Id).ToList();
    var held0 = db.Entry(stores[0]);
    stores[0].Name = "S1-Mod";
    stores[1].Name = "S2-Mod";

    var allDetects = 0;
    var companyDetects = 0;
    var totalEntityDetects = 0;
    db.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
    db.ChangeTracker.DetectingEntityChanges += (_, e) =>
    {
        totalEntityDetects++;
        if (e.Entry.Entity is Company) companyDetects++;
    };

    sqlCapture.Clear();
    var staged = await repo.UpdateRangeAsync(stores);
    var stagingAll = allDetects;
    var stagingCompany = companyDetects;
    var stagingEntity = totalEntityDetects;
    var heldState = held0.State;
    var autoDetectAfterStaging = db.ChangeTracker.AutoDetectChangesEnabled;
    var sqlAfterStaging = sqlCapture.Commands.Count;

    var written = await repo.SaveChangesAsync();
    var updateSqls = sqlCapture.Commands.Where(c => c.Contains("UPDATE ", StringComparison.OrdinalIgnoreCase)).ToList();
    var minimalSql = updateSqls.Count > 0
        && updateSqls.All(c => c.Contains("[Stores]", StringComparison.OrdinalIgnoreCase)
            && c.Contains("[Name]", StringComparison.OrdinalIgnoreCase)
            && !c.Contains("[City]", StringComparison.OrdinalIgnoreCase)
            && !c.Contains("[Companies]", StringComparison.OrdinalIgnoreCase));

    CheckCondition("shared-principal-deferred",
        staged == 0 && sqlAfterStaging == 0 && stagingAll == 1 && stagingCompany == 1 && stagingEntity == 21
        && heldState == EntityState.Modified && autoDetectAfterStaging
        && allDetects == 2 && companyDetects == 2 && totalEntityDetects == 42
        && written == 2 && minimalSql,
        $"staged={staged}, held={heldState}, staging=(all:{stagingAll},co:{stagingCompany},ent:{stagingEntity}), afterSave=(all:{allDetects},co:{companyDetects},ent:{totalEntityDetects}), written={written}, minimalSql={minimalSql}");
}

async Task VerifySharedPrincipalAutoSaveAsync()
{
    await ResetAsync();
    int companyId;
    await using (var seed = new UpdateRangeDbContext(options))
    {
        var co = new Company { Name = "Globex" };
        for (var i = 1; i <= 50; i++)
        {
            co.Stores.Add(new Store { Name = $"G{i}", City = $"Town{i}" });
        }
        seed.Companies.Add(co);
        await seed.SaveChangesAsync();
        companyId = co.Id;
    }

    await using var db = new UpdateRangeDbContext(options);
    var repo = new StoreRepository(db);
    var company = await db.Companies.Include(c => c.Stores).SingleAsync(c => c.Id == companyId);
    var stores = company.Stores.OrderBy(s => s.Id).ToList();
    for (var i = 0; i < 25; i++)
    {
        stores[i].Name = $"G{i + 1}-Updated";
    }

    var allDetects = 0;
    var companyDetects = 0;
    var totalEntityDetects = 0;
    db.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
    db.ChangeTracker.DetectingEntityChanges += (_, e) =>
    {
        totalEntityDetects++;
        if (e.Entry.Entity is Company) companyDetects++;
    };

    sqlCapture.Clear();
    var written = await repo.UpdateRangeAsync(stores);
    var firstAll = allDetects;
    var firstCo = companyDetects;
    var firstEnt = totalEntityDetects;
    var autoDetect = db.ChangeTracker.AutoDetectChangesEnabled;

    // Unchanged second call emits 0 SQL
    sqlCapture.Clear();
    var noop = await repo.UpdateRangeAsync(stores);
    var noopSql = sqlCapture.Commands.Count;

    await using var verify = new UpdateRangeDbContext(options);
    var updatedCount = await verify.Stores.CountAsync(s => s.Name.EndsWith("-Updated"));
    CheckCondition("shared-principal-autosave",
        written == 25 && updatedCount == 25 && firstAll == 2 && firstCo == 2 && firstEnt == 102
        && autoDetect && noop == 0 && noopSql == 0,
        $"written={written}, dbUpdated={updatedCount}, all={firstAll}, co={firstCo}, ent={firstEnt}, autoDetect={autoDetect}, noop={noop}, noopSql={noopSql}");
}

async Task VerifyFlatTrackedNoDoubleDetectAsync()
{
    await ResetAsync();
    await using (var seed = new UpdateRangeDbContext(options))
    {
        for (var i = 1; i <= 50; i++)
        {
            seed.Depots.Add(new Depot { Name = $"D{i}", Spot = new Spot { Label = $"L{i}" }, Primary = new Location { Aisle = $"A{i}" } });
        }
        await seed.SaveChangesAsync();
    }

    await using var db = new UpdateRangeDbContext(options);
    var repo = new DepotRepository(db);
    var depots = await db.Depots.OrderBy(d => d.Id).ToListAsync();
    for (var i = 0; i < 25; i++)
    {
        depots[i].Name = $"D{i + 1}-FlatMod";
    }

    var allDetects = 0;
    var entityDetects = 0;
    db.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
    db.ChangeTracker.DetectingEntityChanges += (_, _) => entityDetects++;

    var written = await repo.UpdateRangeAsync(depots);
    // 50 Depots + 50 owned Locations = 100 entries per ChangeTracker.DetectChanges() pass (200 across upfront + SaveChangesAsync,
    // with 0 per-item entry.DetectChanges() calls; baseline fired 50 per-item root detections + 100 on SaveChangesAsync = 150).
    CheckCondition("flat-tracked-batch-detect",
        written == 25 && allDetects == 2 && entityDetects == 200 && db.ChangeTracker.AutoDetectChangesEnabled,
        $"written={written}, all={allDetects}, ent={entityDetects}, autoDetect={db.ChangeTracker.AutoDetectChangesEnabled}");
}

async Task VerifyDetachedRepoAndFactoryAsync()
{
    await ResetAsync();
    int companyId;
    List<Store> detachedStores;
    List<Depot> detachedDepots;
    await using (var seed = new UpdateRangeDbContext(options))
    {
        var co = new Company { Name = "RootKeep" };
        for (var i = 1; i <= 50; i++)
        {
            co.Stores.Add(new Store { Name = $"S{i}", City = $"C{i}" });
        }
        seed.Companies.Add(co);
        seed.Depots.AddRange(
            new Depot { Name = "B1", Spot = new Spot { Label = "L1" }, Primary = new Location { Aisle = "A1" } },
            new Depot { Name = "B2", Spot = new Spot { Label = "L2" }, Primary = new Location { Aisle = "A2" } });
        await seed.SaveChangesAsync();
        companyId = co.Id;
    }

    await using (var reader = new UpdateRangeDbContext(options))
    {
        detachedStores = await reader.Stores.AsNoTracking().Include(s => s.Company).OrderBy(s => s.Id).ToListAsync();
        detachedDepots = await reader.Depots.AsNoTracking().OrderBy(d => d.Id).ToListAsync();
    }

    // RepositoryBase<Store> detached batch
    foreach (var s in detachedStores)
    {
        s.Name += "-Repo";
        s.Company.Name = "MustNotOverwrite";
    }
    await using (var db = new UpdateRangeDbContext(options))
    {
        var allDetects = 0;
        db.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
        var repo = new StoreRepository(db);
        var written = await repo.UpdateRangeAsync(detachedStores);
        var repoAll = allDetects;
        var autoDetect = db.ChangeTracker.AutoDetectChangesEnabled;
        var onlyStoresTracked = db.ChangeTracker.Entries().All(e => e.Entity is Store);
        CheckCondition("detached-repo-batch-50",
            written == 50 && repoAll == 1 && autoDetect && onlyStoresTracked,
            $"written={written}, all={repoAll}, autoDetect={autoDetect}, onlyStoresTracked={onlyStoresTracked}");
    }

    // ContextFactoryRepositoryBaseOfT<Store> detached batch
    foreach (var s in detachedStores)
    {
        s.Name += "-Factory";
    }
    var factoryAllDetects = 0;
    var factory = new TrackingContextFactory(options, ctx => ctx.ChangeTracker.DetectingAllChanges += (_, _) => factoryAllDetects++);
    var factoryRepo = new FactoryStoreRepository(factory);
    var factoryWritten = await factoryRepo.UpdateRangeAsync(detachedStores);

    // Detached Depot root-only boundary (ComplexProperty updates, OwnsOne stays unchanged)
    foreach (var d in detachedDepots)
    {
        d.Name += "-Root";
        d.Spot.Label += "-New";
        d.Primary.Aisle += "-MustNotSave";
    }
    var factoryDepotRepo = new FactoryDepotRepository(new TrackingContextFactory(options, _ => { }));
    var depotWritten = await factoryDepotRepo.UpdateRangeAsync(detachedDepots);

    await using var verify = new UpdateRangeDbContext(options);
    var companyName = (await verify.Companies.AsNoTracking().SingleAsync(c => c.Id == companyId)).Name;
    var factoryCount = await verify.Stores.CountAsync(s => s.Name.EndsWith("-Repo-Factory"));
    var depots = await verify.Depots.AsNoTracking().OrderBy(d => d.Id).ToListAsync();
    var boundaryOk = depotWritten == 2
        && depots[0].Name == "B1-Root" && depots[0].Spot.Label == "L1-New" && depots[0].Primary.Aisle == "A1"
        && depots[1].Name == "B2-Root" && depots[1].Spot.Label == "L2-New" && depots[1].Primary.Aisle == "A2";

    CheckCondition("detached-factory-and-boundary",
        factoryWritten == 50 && factoryAllDetects == 1 && factoryCount == 50 && companyName == "RootKeep" && boundaryOk,
        $"factoryWritten={factoryWritten}, all={factoryAllDetects}, dbCount={factoryCount}, company={companyName}, boundaryOk={boundaryOk}");
}

async Task VerifyMixedStatesBatchAsync()
{
    await ResetAsync();
    int companyId;
    int s1Id, s2Id, s3Id;
    await using (var seed = new UpdateRangeDbContext(options))
    {
        var co = new Company { Name = "MixCo" };
        var s1 = new Store { Name = "One", City = "BOS" };
        var s2 = new Store { Name = "Two", City = "NYC" };
        var s3 = new Store { Name = "Three", City = "SFO" };
        co.Stores.AddRange([s1, s2, s3]);
        seed.Companies.Add(co);
        await seed.SaveChangesAsync();
        companyId = co.Id;
        s1Id = s1.Id;
        s2Id = s2.Id;
        s3Id = s3.Id;
    }

    await using var db = new UpdateRangeDbContext(options);
    var repo = new DeferredStoreRepository(db);
    var trackedMod = await db.Stores.SingleAsync(s => s.Id == s1Id);
    var heldMod = db.Entry(trackedMod);
    var trackedUnchanged = await db.Stores.SingleAsync(s => s.Id == s2Id);
    trackedMod.Name = "One-Mod";
    var trackedAdded = new Store { Name = "Four-Added", City = "LA", CompanyId = companyId };
    db.Stores.Add(trackedAdded);
    var detached = new Store { Id = s3Id, Name = "Three-Det", City = "SFO", CompanyId = companyId };

    var allDetects = 0;
    var entityDetects = 0;
    db.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
    db.ChangeTracker.DetectingEntityChanges += (_, _) => entityDetects++;

    await repo.UpdateRangeAsync([trackedMod, trackedUnchanged, trackedAdded, detached]);
    var stagingAll = allDetects;
    var stagingDetects = entityDetects;
    var heldState = heldMod.State;
    var autoDetect = db.ChangeTracker.AutoDetectChangesEnabled;
    var written = await repo.SaveChangesAsync();

    await using var verify = new UpdateRangeDbContext(options);
    var names = await verify.Stores.AsNoTracking().OrderBy(s => s.Id).Select(s => s.Name).ToListAsync();
    CheckCondition("mixed-states-batch",
        stagingAll == 0 && stagingDetects == 3 && heldState == EntityState.Modified && autoDetect && written == 3
        && names.SequenceEqual(["One-Mod", "Two", "Three-Det", "Four-Added"]),
        $"stagingAll={stagingAll}, stagingDetects={stagingDetects}, held={heldState}, autoDetect={autoDetect}, written={written}, names=[{string.Join(",", names)}]");
}

async Task VerifyMixedReparentingPreservedAsync()
{
    await ResetAsync();
    await using (var seed = new UpdateRangeDbContext(options))
    {
        seed.Nodes.AddRange(
            new Node { Id = 1, Label = "P1" },
            new Node { Id = 2, Label = "P2" },
            new Node { Id = 3, ParentId = 1, Label = "Child" });
        await seed.SaveChangesAsync();
    }

    await using (var db = new UpdateRangeDbContext(options))
    {
        var child = await db.Nodes.SingleAsync(n => n.Id == 3);
        child.Parent = await db.Nodes.SingleAsync(n => n.Id == 2);
        var detachedOldParent = new Node { Id = 1, Label = "P1-Updated" };
        await new NodeRepository(db).UpdateRangeAsync([child, detachedOldParent]);
    }

    await using var verify = new UpdateRangeDbContext(options);
    var parentId = (await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 3)).ParentId;
    var p1Label = (await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 1)).Label;
    CheckCondition("mixed-reparenting-preserved",
        parentId == 2 && p1Label == "P1-Updated",
        $"parentId={parentId}, p1Label={p1Label}");
}

async Task VerifyDetachedReachableGrandchildProtectedAsync()
{
    await ResetAsync();
    int principalId, moveId, grandchildId, otherId;
    await using (var seed = new UpdateRangeDbContext(options))
    {
        var principal = new IdentityNode { Label = "principal" };
        var move = new IdentityNode { Label = "move" };
        var grandchild = new IdentityNode { Label = "protected", Parent = move };
        var other = new IdentityNode { Label = "other" };
        seed.IdentityNodes.AddRange(principal, move, grandchild, other);
        await seed.SaveChangesAsync();
        principalId = principal.Id;
        moveId = move.Id;
        grandchildId = grandchild.Id;
        otherId = other.Id;
    }

    int written;
    await using (var db = new UpdateRangeDbContext(options))
    {
        var parent = await db.IdentityNodes.SingleAsync(n => n.Id == principalId);
        var detached = new IdentityNode { Id = moveId, Label = "updated", Parent = parent, ParentId = parent.Id };
        detached.Children.Add(new IdentityNode { Id = grandchildId, ParentId = moveId, Label = "stale" });
        parent.Children.Add(detached);
        written = await new IdentityNodeRepository(db).UpdateRangeAsync([detached, new IdentityNode { Id = otherId, Label = "also updated" }]);
    }

    await using var verify = new UpdateRangeDbContext(options);
    var grandchildLabel = (await verify.IdentityNodes.AsNoTracking().SingleAsync(n => n.Id == grandchildId)).Label;
    var moveRow = await verify.IdentityNodes.AsNoTracking().SingleAsync(n => n.Id == moveId);
    CheckCondition("detached-reachable-grandchild-protected",
        written == 2 && grandchildLabel == "protected" && moveRow.Label == "updated" && moveRow.ParentId == principalId,
        $"written={written}, grandchild={grandchildLabel}, move=({moveRow.Label},{moveRow.ParentId})");
}

async Task VerifyDetachedNewParentBeforeTrackedChildAsync()
{
    await ResetAsync();
    await using (var seed = new UpdateRangeDbContext(options))
    {
        seed.Nodes.AddRange(
            new Node { Id = 1, Label = "P1" },
            new Node { Id = 2, Label = "P2" },
            new Node { Id = 3, ParentId = 1, Label = "Child" });
        await seed.SaveChangesAsync();
    }

    int written;
    await using (var db = new UpdateRangeDbContext(options))
    {
        var child = await db.Nodes.SingleAsync(n => n.Id == 3);
        var detachedNewParent = new Node { Id = 2, Label = "P2-upd" };
        child.Parent = detachedNewParent;
        var repo = new DeferredNodeRepository(db);
        await repo.UpdateRangeAsync([detachedNewParent, child]);
        written = await repo.SaveChangesAsync();
    }

    await using var verify = new UpdateRangeDbContext(options);
    var node2 = await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 2);
    var node3 = await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 3);
    CheckCondition("detached-new-parent-before-tracked-child",
        written == 2 && node2.Label == "P2-upd" && node3.ParentId == 2,
        $"written={written}, node2={node2.Label}, node3.ParentId={node3.ParentId}");
}

async Task VerifyTrackedPrefixBeforeDetachedProtectedAsync()
{
    await ResetAsync();
    int principalId, moveId, grandchildId, aId, bId;
    await using (var seed = new UpdateRangeDbContext(options))
    {
        var principal = new IdentityNode { Label = "principal" };
        var move = new IdentityNode { Label = "move" };
        var grandchild = new IdentityNode { Label = "protected", Parent = move };
        var a = new IdentityNode { Label = "a" };
        var b = new IdentityNode { Label = "b" };
        seed.IdentityNodes.AddRange(principal, move, grandchild, a, b);
        seed.Nodes.AddRange(
            new Node { Id = 1, Label = "P1" },
            new Node { Id = 2, Label = "P2" },
            new Node { Id = 3, ParentId = 1, Label = "Child" },
            new Node { Id = 4, Label = "N4" },
            new Node { Id = 5, Label = "N5" });
        await seed.SaveChangesAsync();
        principalId = principal.Id;
        moveId = move.Id;
        grandchildId = grandchild.Id;
        aId = a.Id;
        bId = b.Id;
    }

    int writtenIdentity;
    await using (var db1 = new UpdateRangeDbContext(options))
    {
        var trackedParent = await db1.IdentityNodes.SingleAsync(n => n.Id == principalId);
        var first = await db1.IdentityNodes.SingleAsync(n => n.Id == aId);
        var second = await db1.IdentityNodes.SingleAsync(n => n.Id == bId);
        var detached = new IdentityNode { Id = moveId, Label = "updated", Parent = trackedParent, ParentId = principalId };
        detached.Children.Add(new IdentityNode { Id = grandchildId, ParentId = moveId, Label = "stale" });
        trackedParent.Children.Add(detached);
        var repo = new DeferredIdentityNodeRepository(db1);
        await repo.UpdateRangeAsync([first, second, detached]);
        writtenIdentity = await repo.SaveChangesAsync();
    }

    int writtenClientKey;
    await using (var db2 = new UpdateRangeDbContext(options))
    {
        var n4 = await db2.Nodes.SingleAsync(n => n.Id == 4);
        var n5 = await db2.Nodes.SingleAsync(n => n.Id == 5);
        var child = await db2.Nodes.SingleAsync(n => n.Id == 3);
        var detachedNewParent = new Node { Id = 2, Label = "P2-upd" };
        child.Parent = detachedNewParent;
        var repo = new DeferredNodeRepository(db2);
        await repo.UpdateRangeAsync([n4, n5, detachedNewParent, child]);
        writtenClientKey = await repo.SaveChangesAsync();
    }

    await using var verify = new UpdateRangeDbContext(options);
    var grandchildLabel = (await verify.IdentityNodes.AsNoTracking().SingleAsync(n => n.Id == grandchildId)).Label;
    var node2 = await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 2);
    var node3 = await verify.Nodes.AsNoTracking().SingleAsync(n => n.Id == 3);
    CheckCondition("tracked-prefix-before-detached-protected",
        writtenIdentity == 1 && grandchildLabel == "protected" && writtenClientKey == 2 && node2.Label == "P2-upd" && node3.ParentId == 2,
        $"writtenIdentity={writtenIdentity}, grandchild={grandchildLabel}, writtenClientKey={writtenClientKey}, node2={node2.Label}, node3.ParentId={node3.ParentId}");
}

async Task VerifyAddedParentNewChildDetectedAsync()
{
    await ResetAsync();
    int existingId;
    await using (var seed = new UpdateRangeDbContext(options))
    {
        var existing = new IdentityNode { Label = "existing" };
        seed.IdentityNodes.Add(existing);
        await seed.SaveChangesAsync();
        existingId = existing.Id;
    }

    int writtenA;
    await using (var db1 = new UpdateRangeDbContext(options))
    {
        var repo = new DeferredIdentityNodeRepository(db1);
        var parent = new IdentityNode { Label = "new-parent-a" };
        await repo.AddAsync(parent);
        var child = new IdentityNode { Label = "new-child-a" };
        parent.Children.Add(child);
        await repo.UpdateRangeAsync([parent, child]);
        writtenA = await repo.SaveChangesAsync();
    }

    EntityState childBState;
    int writtenB;
    int parentBId;
    await using (var db2 = new UpdateRangeDbContext(options))
    {
        var repo = new DeferredIdentityNodeRepository(db2);
        var parent = new IdentityNode { Label = "new-parent-b" };
        await repo.AddAsync(parent);
        var child = new IdentityNode { Label = "new-child-b" };
        var heldChild = db2.Entry(child);
        parent.Children.Add(child);
        var detached = new IdentityNode { Id = existingId, Label = "existing-upd" };
        await repo.UpdateRangeAsync([parent, detached]);
        childBState = heldChild.State;
        db2.ChangeTracker.AutoDetectChangesEnabled = false;
        writtenB = await repo.SaveChangesAsync();
        parentBId = parent.Id;
    }

    await using var verify = new UpdateRangeDbContext(options);
    var existingLabel = (await verify.IdentityNodes.AsNoTracking().SingleAsync(n => n.Id == existingId)).Label;
    var storedChildrenB = await verify.IdentityNodes.AsNoTracking().CountAsync(n => n.ParentId == parentBId);
    CheckCondition("added-parent-new-child-detected",
        writtenA == 2 && childBState == EntityState.Added && writtenB == 3 && existingLabel == "existing-upd" && storedChildrenB == 1,
        $"writtenA={writtenA}, childBState={childBState}, writtenB={writtenB}, existing={existingLabel}, storedChildrenB={storedChildrenB}");
}

async Task VerifyInterleavedMixedLinearAsync()
{
    await ResetAsync();
    await using (var seed = new UpdateRangeDbContext(options))
    {
        for (var i = 1; i <= 150; i++)
        {
            seed.Nodes.Add(new Node { Id = i, Label = $"N{i}" });
        }
        await seed.SaveChangesAsync();
    }

    await using var db = new UpdateRangeDbContext(options);
    var batch = new List<Node>(150);
    for (var i = 1; i <= 150; i++)
    {
        var node = new Node { Id = i, Label = $"N{i}" };
        if (i % 3 != 0)
        {
            db.Attach(node);
        }
        else
        {
            node.Label = $"N{i}-Det";
        }
        batch.Add(node);
    }

    var allDetects = 0;
    var entityDetects = 0;
    db.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
    db.ChangeTracker.DetectingEntityChanges += (_, _) => entityDetects++;

    var repo = new DeferredNodeRepository(db);
    await repo.UpdateRangeAsync(batch);
    CheckCondition("interleaved-mixed-linear",
        allDetects == 0 && entityDetects == 100 && db.ChangeTracker.AutoDetectChangesEnabled,
        $"all={allDetects}, ent={entityDetects}, autoDetect={db.ChangeTracker.AutoDetectChangesEnabled}");
}

async Task VerifyDeferredDisableAutoDetectPersistsAsync()
{
    await ResetAsync();
    await using (var seed = new UpdateRangeDbContext(options))
    {
        seed.Nodes.AddRange(
            new Node { Id = 1, Label = "Single-Orig" },
            new Node { Id = 2, Label = "Multi-Orig-1" },
            new Node { Id = 3, Label = "Multi-Orig-2" });
        await seed.SaveChangesAsync();
    }

    EntityState singleHeldState;
    int singleWritten;
    await using (var db1 = new UpdateRangeDbContext(options))
    {
        var repo = new DeferredNodeRepository(db1);
        var n1 = await db1.Nodes.SingleAsync(n => n.Id == 1);
        var held = db1.Entry(n1);
        n1.Label = "Single-Updated";
        await repo.UpdateRangeAsync([n1]);
        singleHeldState = held.State;
        db1.ChangeTracker.AutoDetectChangesEnabled = false;
        singleWritten = await repo.SaveChangesAsync();
    }

    EntityState multiHeldState;
    int multiWritten;
    await using (var db2 = new UpdateRangeDbContext(options))
    {
        var repo = new DeferredNodeRepository(db2);
        var batch = await db2.Nodes.Where(n => n.Id >= 2).OrderBy(n => n.Id).ToListAsync();
        var held = db2.Entry(batch[0]);
        batch[0].Label = "Multi-Updated-1";
        await repo.UpdateRangeAsync(batch);
        multiHeldState = held.State;
        db2.ChangeTracker.AutoDetectChangesEnabled = false;
        multiWritten = await repo.SaveChangesAsync();
    }

    await using var verify = new UpdateRangeDbContext(options);
    var labels = await verify.Nodes.AsNoTracking().OrderBy(n => n.Id).Select(n => n.Label).ToListAsync();
    CheckCondition("deferred-disable-autodetect-persists",
        singleHeldState == EntityState.Modified && singleWritten == 1
        && multiHeldState == EntityState.Modified && multiWritten == 1
        && labels.SequenceEqual(["Single-Updated", "Multi-Updated-1", "Multi-Orig-2"]),
        $"single=({singleHeldState},{singleWritten}), multi=({multiHeldState},{multiWritten}), labels=[{string.Join(",", labels)}]");
}

async Task VerifyAutoDetectFalsePreservedAsync()
{
    await ResetAsync();
    int s1Id, s2Id, s3Id;
    await using (var seed = new UpdateRangeDbContext(options))
    {
        var co = new Company { Name = "ManualCo" };
        var s1 = new Store { Name = "BatchMod", City = "A" };
        var s2 = new Store { Name = "BatchSame", City = "B" };
        var s3 = new Store { Name = "Unrelated", City = "C" };
        co.Stores.AddRange([s1, s2, s3]);
        seed.Companies.Add(co);
        await seed.SaveChangesAsync();
        s1Id = s1.Id;
        s2Id = s2.Id;
        s3Id = s3.Id;
    }

    await using var db = new UpdateRangeDbContext(options);
    var repo = new DeferredStoreRepository(db);
    var s1Loaded = await db.Stores.SingleAsync(s => s.Id == s1Id);
    var s2Loaded = await db.Stores.SingleAsync(s => s.Id == s2Id);
    var s3Loaded = await db.Stores.SingleAsync(s => s.Id == s3Id);

    db.ChangeTracker.AutoDetectChangesEnabled = false;
    s1Loaded.Name = "BatchMod-Updated";
    s3Loaded.Name = "Unrelated-MustNotDetect";

    var allDetects = 0;
    var entityDetects = 0;
    db.ChangeTracker.DetectingAllChanges += (_, _) => allDetects++;
    db.ChangeTracker.DetectingEntityChanges += (_, _) => entityDetects++;

    await repo.UpdateRangeAsync([s1Loaded, s2Loaded]);
    var autoDetect = db.ChangeTracker.AutoDetectChangesEnabled;
    var state1 = db.Entry(s1Loaded).State;
    var state2 = db.Entry(s2Loaded).State;
    var state3 = db.Entry(s3Loaded).State;
    var written = await repo.SaveChangesAsync();

    await using var verify = new UpdateRangeDbContext(options);
    var rows = await verify.Stores.AsNoTracking().OrderBy(s => s.Id).Select(s => s.Name).ToListAsync();
    CheckCondition("auto-detect-false-preserved",
        allDetects == 0 && entityDetects == 2 && !autoDetect
        && state1 == EntityState.Modified && state2 == EntityState.Unchanged && state3 == EntityState.Unchanged
        && written == 1 && rows.SequenceEqual(["BatchMod-Updated", "BatchSame", "Unrelated"]),
        $"all={allDetects}, ent={entityDetects}, autoDetect={autoDetect}, states=({state1},{state2},{state3}), written={written}, rows=[{string.Join(",", rows)}]");
}

async Task VerifyDuplicateKeyRestoresFlagAsync()
{
    await using var dbTrue = new UpdateRangeDbContext(options);
    var repoTrue = new DeferredStoreRepository(dbTrue);
    sqlCapture.Clear();
    var threwTrue = false;
    try
    {
        await repoTrue.UpdateRangeAsync([new Store { Id = 999, Name = "A", CompanyId = 1 }, new Store { Id = 999, Name = "B", CompanyId = 1 }]);
    }
    catch (InvalidOperationException)
    {
        threwTrue = true;
    }

    await using var dbFalse = new UpdateRangeDbContext(options);
    dbFalse.ChangeTracker.AutoDetectChangesEnabled = false;
    var repoFalse = new DeferredStoreRepository(dbFalse);
    var threwFalse = false;
    try
    {
        await repoFalse.UpdateRangeAsync([new Store { Id = 999, Name = "A", CompanyId = 1 }, new Store { Id = 999, Name = "B", CompanyId = 1 }]);
    }
    catch (InvalidOperationException)
    {
        threwFalse = true;
    }

    CheckCondition("duplicate-key-restores-flag",
        threwTrue && dbTrue.ChangeTracker.AutoDetectChangesEnabled
        && threwFalse && !dbFalse.ChangeTracker.AutoDetectChangesEnabled
        && sqlCapture.Commands.Count == 0,
        $"threwTrue={threwTrue}, afterTrue={dbTrue.ChangeTracker.AutoDetectChangesEnabled}, threwFalse={threwFalse}, afterFalse={dbFalse.ChangeTracker.AutoDetectChangesEnabled}, sql={sqlCapture.Commands.Count}");
}

async Task VerifyNullElementEagerAsync()
{
    await using var db = new UpdateRangeDbContext(options);
    var repo = new StoreRepository(db);
    var created = 0;
    var factoryRepo = new FactoryStoreRepository(new TrackingContextFactory(options, _ => created++));
    var valid = new Store { Id = 1, Name = "Valid", CompanyId = 1 };

    sqlCapture.Clear();
    var threwRepo = false;
    try { await repo.UpdateRangeAsync([valid, null!]); }
    catch (ArgumentNullException) { threwRepo = true; }

    var threwFactory = false;
    try { await factoryRepo.UpdateRangeAsync([valid, null!]); }
    catch (ArgumentNullException) { threwFactory = true; }

    CheckCondition("null-element-eager",
        threwRepo && threwFactory && sqlCapture.Commands.Count == 0 && created == 0
        && db.ChangeTracker.AutoDetectChangesEnabled && !db.ChangeTracker.Entries().Any(),
        $"threwRepo={threwRepo}, threwFactory={threwFactory}, sql={sqlCapture.Commands.Count}, factoryContexts={created}, autoDetect={db.ChangeTracker.AutoDetectChangesEnabled}");
}

sealed class SqlCaptureInterceptor : DbCommandInterceptor
{
    public List<string> Commands { get; } = [];
    public void Clear() => Commands.Clear();

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        Commands.Add(command.CommandText);
        return base.ReaderExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
    {
        Commands.Add(command.CommandText);
        return base.NonQueryExecuting(command, eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Commands.Add(command.CommandText);
        return base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }
}

sealed class Company
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public List<Store> Stores { get; set; } = [];
}

sealed class Store
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string City { get; set; } = string.Empty;
    public int CompanyId { get; set; }
    public Company Company { get; set; } = null!;
}

sealed class Spot
{
    public string Label { get; set; } = string.Empty;
}

sealed class Location
{
    public string Aisle { get; set; } = string.Empty;
}

sealed class Depot
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public Spot Spot { get; set; } = new();
    public Location Primary { get; set; } = new();
}

sealed class Node
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; }
    public int? ParentId { get; set; }
    public Node? Parent { get; set; }
    public List<Node> Children { get; set; } = [];
    public string Label { get; set; } = string.Empty;
}

sealed class IdentityNode
{
    public int Id { get; set; }
    public int? ParentId { get; set; }
    public IdentityNode? Parent { get; set; }
    public List<IdentityNode> Children { get; set; } = [];
    public string Label { get; set; } = string.Empty;
}

sealed class UpdateRangeDbContext(DbContextOptions<UpdateRangeDbContext> options) : DbContext(options)
{
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Store> Stores => Set<Store>();
    public DbSet<Depot> Depots => Set<Depot>();
    public DbSet<Node> Nodes => Set<Node>();
    public DbSet<IdentityNode> IdentityNodes => Set<IdentityNode>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Depot>(b =>
        {
            b.ComplexProperty(d => d.Spot);
            b.OwnsOne(d => d.Primary);
        });
    }
}

sealed class StoreRepository(UpdateRangeDbContext dbContext) : RepositoryBase<Store>(dbContext);

sealed class DeferredStoreRepository(UpdateRangeDbContext dbContext) : RepositoryBase<Store>(dbContext)
{
    protected override bool AutoSaveChanges => false;
}

sealed class DepotRepository(UpdateRangeDbContext dbContext) : RepositoryBase<Depot>(dbContext);

sealed class NodeRepository(UpdateRangeDbContext dbContext) : RepositoryBase<Node>(dbContext);

sealed class DeferredNodeRepository(UpdateRangeDbContext dbContext) : RepositoryBase<Node>(dbContext)
{
    protected override bool AutoSaveChanges => false;
}

sealed class IdentityNodeRepository(UpdateRangeDbContext dbContext) : RepositoryBase<IdentityNode>(dbContext);

sealed class DeferredIdentityNodeRepository(UpdateRangeDbContext dbContext) : RepositoryBase<IdentityNode>(dbContext)
{
    protected override bool AutoSaveChanges => false;
}

sealed class FactoryStoreRepository(IDbContextFactory<UpdateRangeDbContext> factory)
    : ContextFactoryRepositoryBaseOfT<Store, UpdateRangeDbContext>(factory);

sealed class FactoryDepotRepository(IDbContextFactory<UpdateRangeDbContext> factory)
    : ContextFactoryRepositoryBaseOfT<Depot, UpdateRangeDbContext>(factory);

sealed class TrackingContextFactory(DbContextOptions<UpdateRangeDbContext> options, Action<UpdateRangeDbContext> onCreate)
    : IDbContextFactory<UpdateRangeDbContext>
{
    public UpdateRangeDbContext CreateDbContext()
    {
        var ctx = new UpdateRangeDbContext(options);
        onCreate(ctx);
        return ctx;
    }
}
