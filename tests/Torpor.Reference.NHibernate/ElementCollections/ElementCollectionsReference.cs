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
    [Test]
    public async Task SchemaExportShapeAndEnumStorage()
    {
        var variant = WorkOrderVariant.Default;
        var tags = await database.ColumnsAsync(variant.TagsTable);
        var flags = await database.ColumnsAsync(variant.FlagsTable);
        var allocations = await database.ColumnsAsync(variant.AllocationsTable);

        await Assert.That(await database.HasPrimaryKeyAsync(variant.TagsTable)).IsFalse();
        await Assert.That(await database.HasPrimaryKeyAsync(variant.FlagsTable)).IsFalse();
        await Assert.That(await database.HasPrimaryKeyAsync(variant.AllocationsTable)).IsFalse();

        await Assert.That(tags["work_order_id"].IsNullable).IsEqualTo("NO");
        await Assert.That(tags["tag"].IsNullable).IsEqualTo("NO");
        await Assert.That(flags["work_order_id"].IsNullable).IsEqualTo("NO");
        await Assert.That(flags["flag"].DataType).IsEqualTo("integer");
        await Assert.That(flags["flag"].IsNullable).IsEqualTo("NO");
        await Assert.That(allocations["work_order_id"].IsNullable).IsEqualTo("NO");
        await Assert.That(allocations["account_code"].IsNullable).IsEqualTo("NO");
        await Assert.That(allocations["amount"].IsNullable).IsEqualTo("NO");
        await Assert.That(allocations["note"].IsNullable).IsEqualTo("YES");
    }

    [Test]
    public async Task WholeCollectionDeleteAndInsertOnScalarEnumAndComponentMutation()
    {
        var variant = WorkOrderVariant.Default;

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

        var addUpdate = log.IndexOf("update", variant.OrderTable);
        var addDelete = log.IndexOf("delete", variant.TagsTable);
        var addInsert = log.IndexOf("insert into", variant.TagsTable);

        await Assert.That(addUpdate).IsGreaterThanOrEqualTo(0);
        await Assert.That(addDelete).IsGreaterThan(addUpdate);
        await Assert.That(log.Statements[addDelete]).DoesNotContain("and tag");
        await Assert.That(addInsert).IsGreaterThan(addDelete);

        await Assert
            .That(await database.TagsAsync(variant.TagsTable, id))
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

        var removeDelete = log.IndexOf("delete", variant.TagsTable);
        var removeInsert = log.IndexOf("insert into", variant.TagsTable);

        await Assert.That(removeDelete).IsGreaterThanOrEqualTo(0);
        await Assert.That(log.Statements[removeDelete]).DoesNotContain("and tag");
        await Assert.That(removeInsert).IsGreaterThan(removeDelete);

        await Assert
            .That(await database.TagsAsync(variant.TagsTable, id))
            .IsEquivalentTo(["a", "b", "c"], CollectionOrdering.Matching);

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);

            _ = order.Flags.Count;
            log.Clear();
            order.Flags.Add(WorkOrderLabel.Fragile);
            tx.Commit();

            await Assert.That(order.Version).IsEqualTo(4);
        }

        var flagUpdate = log.IndexOf("update", variant.OrderTable);
        var flagDelete = log.IndexOf("delete", variant.FlagsTable);
        var flagInsert = log.IndexOf("insert into", variant.FlagsTable);

        await Assert.That(flagUpdate).IsGreaterThanOrEqualTo(0);
        await Assert.That(flagDelete).IsGreaterThan(flagUpdate);
        await Assert.That(log.Statements[flagDelete]).DoesNotContain("and flag");
        await Assert.That(flagInsert).IsGreaterThan(flagDelete);

        await Assert
            .That(await database.FlagsAsync(variant.FlagsTable, id))
            .IsEquivalentTo([1, 2, 3], CollectionOrdering.Matching);

        await Assert
            .That(await database.IntColumnAsync(variant.OrderTable, "version", id))
            .IsEqualTo(4);

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);
            var second = order.Allocations.Single(a => a.AccountCode == "200");

            log.Clear();
            second.Note = "updated";
            tx.Commit();

            await Assert.That(order.Version).IsEqualTo(5);
        }

        var compUpdate = log.IndexOf("update", variant.OrderTable);
        var compDelete = log.IndexOf("delete", variant.AllocationsTable);
        var compInsert = log.IndexOf("insert into", variant.AllocationsTable);

        await Assert.That(compUpdate).IsGreaterThanOrEqualTo(0);
        await Assert.That(compDelete).IsGreaterThan(compUpdate);
        await Assert.That(log.Statements[compDelete]).DoesNotContain("account_code");
        await Assert.That(log.Statements[compDelete]).DoesNotContain("amount");
        await Assert.That(log.Statements[compDelete]).DoesNotContain("note");
        await Assert.That(compInsert).IsGreaterThan(compDelete);

        await Assert
            .That(await database.AllocationNoteAsync(variant.AllocationsTable, id, "200"))
            .IsEqualTo("updated");

        await Assert
            .That(await database.IntColumnAsync(variant.OrderTable, "version", id))
            .IsEqualTo(5);
    }

    [Test]
    public async Task EmptyBagFlushAndNoOpMutations()
    {
        var variant = WorkOrderVariant.Default;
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
        await Assert.That(log.IndexOf("insert into", variant.OrderTable)).IsEqualTo(0);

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
            await Assert.That(log.IndexOf("update", variant.OrderTable)).IsEqualTo(0);
            await Assert.That(log.IndexOf("delete", variant.TagsTable)).IsEqualTo(1);
            await Assert.That(log.IndexOf("insert into", variant.TagsTable)).IsEqualTo(-1);
        }

        await Assert.That(await database.RowCountAsync(variant.TagsTable, nonEmptyId)).IsEqualTo(0);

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
        var variant = WorkOrderVariant.Default;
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
            await Assert.That(log.IndexOf("update", variant.OrderTable)).IsEqualTo(0);
            await Assert.That(log.IndexOf("delete", variant.TagsTable)).IsEqualTo(1);
            await Assert.That(log.IndexOf("insert into", variant.TagsTable)).IsEqualTo(2);
        }

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);

            log.Clear();
            order.Tags.Add("three");

            await Assert.That(NHibernateUtil.IsInitialized(order.Tags)).IsTrue();
            await Assert.That(log.IndexOf("select", variant.TagsTable)).IsGreaterThanOrEqualTo(0);

            log.Clear();
            tx.Commit();

            await Assert.That(order.Version).IsEqualTo(3);
            await Assert.That(log.IndexOf("update", variant.OrderTable)).IsEqualTo(0);
            await Assert.That(log.IndexOf("delete", variant.TagsTable)).IsEqualTo(1);
            await Assert.That(log.IndexOf("insert into", variant.TagsTable)).IsEqualTo(2);
        }

        await Assert
            .That(await database.TagsAsync(variant.TagsTable, id))
            .IsEquivalentTo(["one", "three", "two"], CollectionOrdering.Matching);

        using (var session = log.Open(database.DefaultSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(id);

            log.Clear();
            session.Delete(order);
            tx.Commit();

            await Assert.That(log.IndexOf("select", variant.TagsTable)).IsEqualTo(-1);
            await Assert.That(log.IndexOf("delete", variant.TagsTable)).IsGreaterThanOrEqualTo(0);

            await Assert
                .That(log.IndexOf("delete", variant.OrderTable))
                .IsGreaterThan(log.IndexOf("delete", variant.TagsTable));
        }

        await Assert.That(await database.RowCountAsync(variant.TagsTable, id)).IsEqualTo(0);

        var noLockId = SeedOrder(database.NoOptLockSessions, ["a"], [], []);
        var noLockVariant = WorkOrderVariant.NoOptLock;

        using (var session = log.Open(database.NoOptLockSessions))
        {
            using var tx = session.BeginTransaction();
            var order = session.Get<WorkOrder>(noLockId);

            _ = order.Tags.Count;
            log.Clear();
            order.Tags.Add("b");
            tx.Commit();

            var noLockDelete = log.IndexOf("delete", noLockVariant.TagsTable);
            var noLockInsert = log.IndexOf("insert into", noLockVariant.TagsTable);

            await Assert.That(order.Version).IsEqualTo(1);
            await Assert.That(log.IndexOf("update", noLockVariant.OrderTable)).IsEqualTo(-1);
            await Assert.That(noLockDelete).IsGreaterThanOrEqualTo(0);
            await Assert.That(noLockInsert).IsGreaterThan(noLockDelete);
        }

        await Assert
            .That(await database.IntColumnAsync(noLockVariant.OrderTable, "version", noLockId))
            .IsEqualTo(1);

        await Assert
            .That(await database.RowCountAsync(noLockVariant.TagsTable, noLockId))
            .IsEqualTo(2);

        await Assert
            .That(await database.TagsAsync(noLockVariant.TagsTable, noLockId))
            .IsEquivalentTo(["a", "b"], CollectionOrdering.Matching);
    }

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
}
