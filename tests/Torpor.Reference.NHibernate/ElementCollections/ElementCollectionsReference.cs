using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;
using TUnit.Assertions.Enums;

namespace Torpor.NHibernateReference.ElementCollections;

/// <summary>
/// Empirical observations of NHibernate 5.7.1 scalar, enum, and component element-collection bag
/// behavior for ADR-0036 Slice 2.
/// </summary>
[ClassDataSource<ElementCollectionsDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ElementCollectionsReference(ElementCollectionsDatabase database)
{
    private static Guid SeedOrder(
        ISessionFactory factory,
        string[] tags,
        WorkOrderLabel[] flags,
        Allocation[] allocations
    )
    {
        var id = Guid.NewGuid();
        using var session = factory.OpenSession();
        using var tx = session.BeginTransaction();

        var order = new WorkOrder { Id = id, Code = "WO-1" };
        foreach (var tag in tags)
        {
            order.Tags.Add(tag);
        }

        foreach (var flag in flags)
        {
            order.Flags.Add(flag);
        }

        foreach (var allocation in allocations)
        {
            order.Allocations.Add(allocation);
        }

        session.Save(order);
        tx.Commit();
        return id;
    }

    [Test]
    public async Task SchemaExportShapeAndEnumStorageObservation()
    {
        var v = WorkOrderVariant.Default;

        foreach (var table in new[] { v.TagsTable, v.FlagsTable, v.AllocationsTable })
        {
            var cols = await database.ColumnsAsync(table);
            var hasPk = await database.HasPrimaryKeyAsync(table);
            var desc = string.Join(
                ", ",
                cols.Select(kv => $"{kv.Key}:{kv.Value.DataType}(nullable={kv.Value.IsNullable})")
            );
            Console.WriteLine($"NH-EC schema {table} (hasPK={hasPk}): {desc}");
        }
    }

    [Test]
    public async Task WholeCollectionDeleteAndInsertOnScalarEnumAndComponentMutation()
    {
        var v = WorkOrderVariant.Default;
        var id = SeedOrder(
            database.DefaultSessions,
            ["a", "b", "a"],
            [WorkOrderLabel.Urgent, WorkOrderLabel.Export],
            [
                new Allocation
                {
                    AccountCode = "100",
                    Amount = 12.50m,
                    Note = "first",
                },
                new Allocation
                {
                    AccountCode = "200",
                    Amount = 7.50m,
                    Note = null,
                },
            ]
        );

        var log = new StatementLog();

        // Scalar add on bag with duplicates
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            _ = order.Tags.Count;
            log.Clear();

            order.Tags.Add("c");
            tx.Commit();
        }

        Console.WriteLine($"NH-EC scalar add SQL: {string.Join(" | ", log.Statements)}");
        await Assert
            .That(await database.TagsAsync(v.TagsTable, id))
            .IsEquivalentTo(["a", "a", "b", "c"], CollectionOrdering.Matching);

        // Scalar remove one duplicate
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            _ = order.Tags.Count;
            log.Clear();

            order.Tags.Remove("a");
            tx.Commit();
        }

        Console.WriteLine($"NH-EC scalar remove dup SQL: {string.Join(" | ", log.Statements)}");
        await Assert
            .That(await database.TagsAsync(v.TagsTable, id))
            .IsEquivalentTo(["a", "b", "c"], CollectionOrdering.Matching);

        // Enum mutation
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            _ = order.Flags.Count;
            log.Clear();

            order.Flags.Add(WorkOrderLabel.Fragile);
            tx.Commit();
        }

        Console.WriteLine($"NH-EC enum add SQL: {string.Join(" | ", log.Statements)}");
        await Assert.That(await database.RowCountAsync(v.FlagsTable, id)).IsEqualTo(3);

        // Component element mutation (nullable leaf)
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            var second = order.Allocations.Single(a => a.AccountCode == "200");
            log.Clear();

            second.Note = "updated";
            tx.Commit();
        }

        Console.WriteLine($"NH-EC component edit SQL: {string.Join(" | ", log.Statements)}");
    }

    [Test]
    public async Task EmptyBagFlushAndNoOpMutationObservations()
    {
        var v = WorkOrderVariant.Default;
        var log = new StatementLog();

        // New order with empty bags
        var emptyId = Guid.NewGuid();
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            session.Save(new WorkOrder { Id = emptyId, Code = "EMPTY" });
            log.Clear();
            tx.Commit();
        }

        Console.WriteLine($"NH-EC new empty flush SQL: {string.Join(" | ", log.Statements)}");

        // Clear confirmed empty bag
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(emptyId);
            _ = order.Tags.Count;
            var before = order.Version;
            log.Clear();
            order.Tags.Clear();
            tx.Commit();

            Console.WriteLine(
                $"NH-EC clear already-empty: version {before} -> {order.Version}; SQL={string.Join(" | ", log.Statements)}"
            );
        }

        // Clear non-empty bag
        var nonEmptyId = SeedOrder(database.DefaultSessions, ["x", "y"], [], []);
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(nonEmptyId);
            _ = order.Tags.Count;
            var before = order.Version;
            log.Clear();
            order.Tags.Clear();
            tx.Commit();

            Console.WriteLine(
                $"NH-EC clear non-empty: version {before} -> {order.Version}; SQL={string.Join(" | ", log.Statements)}"
            );
        }

        await Assert.That(await database.RowCountAsync(v.TagsTable, nonEmptyId)).IsEqualTo(0);

        // Remove absent element
        var absentId = SeedOrder(database.DefaultSessions, ["x"], [], []);
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(absentId);
            _ = order.Tags.Count;
            var before = order.Version;
            log.Clear();
            var removed = order.Tags.Remove("missing");
            tx.Commit();

            Console.WriteLine(
                $"NH-EC remove absent (removed={removed}): version {before} -> {order.Version}; SQL={string.Join(" | ", log.Statements)}"
            );
        }
    }

    [Test]
    public async Task OwnerVersionBumpUnloadedAddAndDeleteObservations()
    {
        var v = WorkOrderVariant.Default;
        var id = SeedOrder(database.DefaultSessions, ["one", "two"], [], []);
        var log = new StatementLog();

        // Remove then re-add same element
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            _ = order.Tags.Count;
            var before = order.Version;
            log.Clear();
            order.Tags.Remove("one");
            order.Tags.Add("one");
            tx.Commit();

            Console.WriteLine(
                $"NH-EC remove+readd: version {before} -> {order.Version}; SQL={string.Join(" | ", log.Statements)}"
            );
        }

        // Add on unloaded bag
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            log.Clear();
            order.Tags.Add("three");
            var initializedDuringAdd = NHibernateUtil.IsInitialized(order.Tags);
            var addSql = string.Join(" | ", log.Statements);
            log.Clear();
            tx.Commit();

            Console.WriteLine(
                $"NH-EC unloaded add: initializedDuringAdd={initializedDuringAdd}; addSQL={addSql}; commitSQL={string.Join(" | ", log.Statements)}"
            );
        }

        // Delete owner with uninitialized bags
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            log.Clear();
            session.Delete(order);
            tx.Commit();

            Console.WriteLine($"NH-EC delete owner SQL: {string.Join(" | ", log.Statements)}");
        }

        await Assert.That(await database.RowCountAsync(v.TagsTable, id)).IsEqualTo(0);

        // OptimisticLock(false) variant
        var noLockId = SeedOrder(database.NoOptLockSessions, ["a"], [], []);
        using (var session = log.Open(database.NoOptLockSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(noLockId);
            _ = order.Tags.Count;
            var before = order.Version;
            log.Clear();
            order.Tags.Add("b");
            tx.Commit();

            Console.WriteLine(
                $"NH-EC OptimisticLock(false) add: version {before} -> {order.Version}; SQL={string.Join(" | ", log.Statements)}"
            );
        }

        await Assert
            .That(
                await database.IntColumnAsync(
                    WorkOrderVariant.NoOptLock.OrderTable,
                    "version",
                    noLockId
                )
            )
            .IsEqualTo(1);
    }
}
