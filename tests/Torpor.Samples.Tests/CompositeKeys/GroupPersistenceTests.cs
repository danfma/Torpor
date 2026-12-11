using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Orders;
using Torpor.Sql;
using GroupContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.CompositeKeys.GroupPersistence,
    Torpor.Samples.Tests.CompositeKeys.Group,
    Torpor.Samples.Tests.CompositeKeys.GroupKey,
    Torpor.Samples.Tests.CompositeKeys.GroupSnapshot
>;

namespace Torpor.Samples.Tests.CompositeKeys;

public sealed class GroupPersistenceTests
{
    [Test]
    public async Task ReadsTheWholeKeyThroughReversedResultOrdinals()
    {
        var id = new GroupKey(Guid.NewGuid(), "natural-key");

        using var reader = new RowReader([
            ("version", 7),
            ("code", id.Code),
            ("tenant_id", id.TenantId),
            ("name", "Class A"),
        ]);

        reader.Read();

        var columns = new ReversedColumns();
        var read = GroupContract.ReadId(reader, columns);
        var group = GroupContract.Hydrate(reader, columns, read);

        await Assert.That(read).IsEqualTo(id);
        await Assert.That(group.Id).IsEqualTo(id);
        await Assert.That(group.Name).IsEqualTo("Class A");
        await Assert.That(group.Version).IsEqualTo(7);
        await Assert.That(GroupContract.Capture(group).Id).IsEqualTo(id);
        await Assert.That(GroupContract.Verify).ThrowsNothing();
    }

    [Test]
    public async Task BindsInKeyOrderAndNeverUpdatesEitherKeyLeaf()
    {
        var id = new GroupKey(Guid.NewGuid(), "natural-key");
        var group = new Group(id, "Class A");
        var snapshot = GroupContract.Capture(group);
        var keys = new RecordingBinder();
        var insert = new RecordingBinder();
        var update = new RecordingBinder();

        GroupContract.BindId(id, keys.Sink());
        GroupContract.BindInsert(group, insert.Sink());
        group.Rename("Class B");

        var changes = GroupContract.Changes(group, snapshot);

        GroupContract.BindUpdate(group, changes, VersionWrite.Checked, update.Sink());

        await Assert.That(keys.ToString()).IsEqualTo($"Guid:{id.TenantId} | String:{id.Code}");
        await Assert
            .That(insert.ToString())
            .IsEqualTo($"String:Class A | Guid:{id.TenantId} | String:{id.Code} | Int32:0");
        await Assert
            .That(update.ToString())
            .IsEqualTo(
                $"String:Class B | Int32:1 | Guid:{id.TenantId} | String:{id.Code} | Int32:0"
            );
        await Assert.That(GroupContract.ChangedOrdinals(group, snapshot)).IsEqualTo("0");

        await Assert
            .That(() =>
                GroupContract.BindUpdate(
                    group,
                    default(ColumnSet).With(1),
                    VersionWrite.Checked,
                    new RecordingBinder().Sink()
                )
            )
            .Throws<ArgumentOutOfRangeException>();
        await Assert
            .That(() =>
                GroupContract.BindUpdate(
                    group,
                    default(ColumnSet).With(2),
                    VersionWrite.Checked,
                    new RecordingBinder().Sink()
                )
            )
            .Throws<ArgumentOutOfRangeException>();
    }
}
