using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;
using TUnit.Assertions.Enums;

namespace Torpor.NHibernateReference.ElementCollections;

/// <summary>
/// Pins observed NHibernate 5.7.1 scalar, enum, and component element-collection bag behavior for
/// ADR-0036 Slice 2.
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
    public async Task SchemaExportShapeAndEnumStorage()
    {
        var v = WorkOrderVariant.Default;

        var tags = await database.ColumnsAsync(v.TagsTable);
        var flags = await database.ColumnsAsync(v.FlagsTable);
        var allocations = await database.ColumnsAsync(v.AllocationsTable);

        await Assert.That(await database.HasPrimaryKeyAsync(v.TagsTable)).IsFalse();
        await Assert.That(await database.HasPrimaryKeyAsync(v.FlagsTable)).IsFalse();
        await Assert.That(await database.HasPrimaryKeyAsync(v.AllocationsTable)).IsFalse();

        await Assert.That(tags["work_order_id"].IsNullable).IsEqualTo("NO");
        await Assert.That(tags["tag"].IsNullable).IsEqualTo("NO");
        await Assert.That(flags["flag"].DataType).IsEqualTo("integer");
        await Assert.That(flags["flag"].IsNullable).IsEqualTo("NO");
        await Assert.That(allocations["account_code"].IsNullable).IsEqualTo("NO");
        await Assert.That(allocations["amount"].IsNullable).IsEqualTo("NO");
        await Assert.That(allocations["note"].IsNullable).IsEqualTo("YES");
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

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            _ = order.Tags.Count;
            log.Clear();

            order.Tags.Add("c");
            tx.Commit();
        }

        var addUpdate = log.IndexOf("update", v.OrderTable);
        var addDelete = log.IndexOf("delete", v.TagsTable);
        var addInsert = log.IndexOf("insert into", v.TagsTable);
        await Assert.That(addUpdate).IsGreaterThanOrEqualTo(0);
        await Assert.That(addDelete).IsGreaterThan(addUpdate);
        await Assert.That(addInsert).IsGreaterThan(addDelete);
        await Assert
            .That(await database.TagsAsync(v.TagsTable, id))
            .IsEquivalentTo(["a", "a", "b", "c"], CollectionOrdering.Matching);

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            _ = order.Tags.Count;
            log.Clear();

            order.Tags.Remove("a");
            tx.Commit();
        }

        await Assert.That(log.IndexOf("delete", v.TagsTable)).IsGreaterThanOrEqualTo(0);
        await Assert
            .That(log.IndexOf("insert into", v.TagsTable))
            .IsGreaterThan(log.IndexOf("delete", v.TagsTable));
        await Assert
            .That(await database.TagsAsync(v.TagsTable, id))
            .IsEquivalentTo(["a", "b", "c"], CollectionOrdering.Matching);

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            _ = order.Flags.Count;
            log.Clear();

            order.Flags.Add(WorkOrderLabel.Fragile);
            tx.Commit();
        }

        await Assert.That(log.IndexOf("delete", v.FlagsTable)).IsGreaterThanOrEqualTo(0);
        await Assert
            .That(log.IndexOf("insert into", v.FlagsTable))
            .IsGreaterThan(log.IndexOf("delete", v.FlagsTable));
        await Assert.That(await database.RowCountAsync(v.FlagsTable, id)).IsEqualTo(3);

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            var second = order.Allocations.Single(a => a.AccountCode == "200");
            log.Clear();

            second.Note = "updated";
            tx.Commit();
        }

        await Assert.That(log.IndexOf("update", v.OrderTable)).IsGreaterThanOrEqualTo(0);
        await Assert
            .That(log.IndexOf("delete", v.AllocationsTable))
            .IsGreaterThan(log.IndexOf("update", v.OrderTable));
        await Assert
            .That(log.IndexOf("insert into", v.AllocationsTable))
            .IsGreaterThan(log.IndexOf("delete", v.AllocationsTable));
    }

    [Test]
    public async Task EmptyBagFlushAndNoOpMutations()
    {
        var v = WorkOrderVariant.Default;
        var log = new StatementLog();

        var emptyId = Guid.NewGuid();
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            session.Save(new WorkOrder { Id = emptyId, Code = "EMPTY" });
            log.Clear();
            tx.Commit();
        }

        await Assert.That(log.Statements.Count).IsEqualTo(1);
        await Assert.That(log.IndexOf("insert into", v.OrderTable)).IsEqualTo(0);

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(emptyId);
            _ = order.Tags.Count;
            log.Clear();
            order.Tags.Clear();
            tx.Commit();

            await Assert.That(order.Version).IsEqualTo(1);
            await Assert.That(log.Statements).IsEmpty();
        }

        var nonEmptyId = SeedOrder(database.DefaultSessions, ["x", "y"], [], []);
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(nonEmptyId);
            _ = order.Tags.Count;
            log.Clear();
            order.Tags.Clear();
            tx.Commit();

            await Assert.That(order.Version).IsEqualTo(2);
            await Assert.That(log.IndexOf("update", v.OrderTable)).IsEqualTo(0);
            await Assert.That(log.IndexOf("delete", v.TagsTable)).IsEqualTo(1);
            await Assert.That(log.IndexOf("insert into", v.TagsTable)).IsEqualTo(-1);
        }

        await Assert.That(await database.RowCountAsync(v.TagsTable, nonEmptyId)).IsEqualTo(0);

        var absentId = SeedOrder(database.DefaultSessions, ["x"], [], []);
        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(absentId);
            _ = order.Tags.Count;
            log.Clear();
            var removed = order.Tags.Remove("missing");
            tx.Commit();

            await Assert.That(removed).IsFalse();
            await Assert.That(order.Version).IsEqualTo(1);
            await Assert.That(log.Statements).IsEmpty();
        }
    }

    [Test]
    public async Task OwnerVersionBumpUnloadedAddAndDelete()
    {
        var v = WorkOrderVariant.Default;
        var id = SeedOrder(database.DefaultSessions, ["one", "two"], [], []);
        var log = new StatementLog();

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            _ = order.Tags.Count;
            log.Clear();
            order.Tags.Remove("one");
            order.Tags.Add("one");
            tx.Commit();

            await Assert.That(order.Version).IsEqualTo(2);
            await Assert.That(log.IndexOf("update", v.OrderTable)).IsEqualTo(0);
            await Assert.That(log.IndexOf("delete", v.TagsTable)).IsEqualTo(1);
            await Assert.That(log.IndexOf("insert into", v.TagsTable)).IsEqualTo(2);
        }

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            log.Clear();
            order.Tags.Add("three");
            await Assert.That(NHibernateUtil.IsInitialized(order.Tags)).IsTrue();
            await Assert.That(log.IndexOf("select", v.TagsTable)).IsGreaterThanOrEqualTo(0);
            log.Clear();
            tx.Commit();

            await Assert.That(log.IndexOf("update", v.OrderTable)).IsEqualTo(0);
            await Assert.That(log.IndexOf("delete", v.TagsTable)).IsEqualTo(1);
            await Assert.That(log.IndexOf("insert into", v.TagsTable)).IsEqualTo(2);
        }

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            log.Clear();
            session.Delete(order);
            tx.Commit();

            await Assert.That(log.IndexOf("select", v.TagsTable)).IsEqualTo(-1);
            await Assert.That(log.IndexOf("delete", v.TagsTable)).IsGreaterThanOrEqualTo(0);
            await Assert
                .That(log.IndexOf("delete", v.OrderTable))
                .IsGreaterThan(log.IndexOf("delete", v.TagsTable));
        }

        await Assert.That(await database.RowCountAsync(v.TagsTable, id)).IsEqualTo(0);

        var noLockId = SeedOrder(database.NoOptLockSessions, ["a"], [], []);
        using (var session = log.Open(database.NoOptLockSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(noLockId);
            _ = order.Tags.Count;
            log.Clear();
            order.Tags.Add("b");
            tx.Commit();

            await Assert.That(order.Version).IsEqualTo(1);
            await Assert
                .That(log.IndexOf("update", WorkOrderVariant.NoOptLock.OrderTable))
                .IsEqualTo(-1);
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
