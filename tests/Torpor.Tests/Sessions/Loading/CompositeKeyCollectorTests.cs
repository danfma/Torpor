using System;
using System.Data;
using System.Threading.Tasks;
using Torpor.Sessions.Loading;
using Torpor.Sql.Binding;
using Torpor.Tests.Conversion.Fakes;

namespace Torpor.Tests.Sessions.Loading;

/// <summary>Batches of composite keys (ADR-0026, Decision 5): one typed array per leaf, and slots found from every leaf.</summary>
public sealed class CompositeKeyCollectorTests
{
    private static readonly Guid Tenant = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid OtherTenant = Guid.Parse("00000000-0000-0000-0000-0000000000a2");

    [Test]
    public async Task BindsOneArrayPerLeafInKeyOrder()
    {
        var binder = new RecordingBinder();
        var collector = new KeyCollector(binder, width: 2);

        BindKey(collector, Tenant, "a");
        BindKey(collector, Tenant, "b");
        collector.BindArray(new InertParameters());

        await Assert.That(collector.Count).IsEqualTo(2);
        await Assert.That(binder.Calls).Count().IsEqualTo(2);
        await Assert.That(binder.Calls[0]).IsEqualTo($"AddArray<Guid>({Tenant},{Tenant})");
        await Assert.That(binder.Calls[1]).IsEqualTo("AddArray<String>(a,b)");
    }

    [Test]
    public async Task TheSameLocalIdInTwoTenantsAreTwoKeys()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        BindKey(collector, Tenant, "a");
        BindKey(collector, OtherTenant, "a");

        await Assert.That(collector.Count).IsEqualTo(2);
    }

    [Test]
    public async Task FindsTheSlotOfARowByEveryLeaf()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        BindKey(collector, Tenant, "a");
        BindKey(collector, OtherTenant, "a");
        BindKey(collector, Tenant, "b");

        using var reader = Rows((OtherTenant, "a"), (Tenant, "b"), (Tenant, "a"));

        await Assert.That(collector.Keys.SlotOf(reader, [0, 1])).IsEqualTo(1);
        reader.Read();
        await Assert.That(collector.Keys.SlotOf(reader, [0, 1])).IsEqualTo(2);
        reader.Read();
        await Assert.That(collector.Keys.SlotOf(reader, [0, 1])).IsEqualTo(0);
    }

    [Test]
    public async Task ARowOfAnotherKeyIsRefused()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        BindKey(collector, Tenant, "a");

        using var reader = Rows((OtherTenant, "a"));

        await Assert
            .That(() => collector.Keys.SlotOf(reader, [0, 1]))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("not asked for");
    }

    [Test]
    public async Task RefusesAKeyThatBindsFewerValuesThanTheKeyColumns()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        collector.Sink().Add(Tenant);

        await Assert
            .That(() => collector.EndKey())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("binds 1 value");
    }

    [Test]
    public async Task RefusesAKeyThatBindsMoreValuesThanTheKeyColumns()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);
        var sink = collector.Sink();

        sink.Add(Tenant);
        sink.Add("a");

        await Assert.That(() => sink.Add("b")).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task RefusesANullLeafAndARepeatedKey()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        await Assert
            .That(() => collector.Sink().AddNull<Guid>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("every column");

        BindKey(collector, Tenant, "a");

        await Assert
            .That(() => BindKey(collector, Tenant, "a"))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task RefusesALaterKeyOfOtherProviderTypes()
    {
        var collector = new KeyCollector(new RecordingBinder(), width: 2);

        BindKey(collector, Tenant, "a");

        await Assert.That(() => BindKey(collector, Tenant, 5)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task AFilteringSinkDropsTheLeavesTheChildMapsItself()
    {
        var binder = new RecordingBinder();
        var sink = binder.Sink().Keeping([false, true]);

        sink.Add(Tenant);
        sink.Add("a");

        await Assert.That(binder.Calls).HasSingleItem();
        await Assert.That(binder.Calls[0]).IsEqualTo("Add<String>(a)");
    }

    private static void BindKey<TFirst, TSecond>(
        KeyCollector collector,
        TFirst first,
        TSecond second
    )
        where TFirst : notnull
        where TSecond : notnull
    {
        var sink = collector.Sink();

        sink.Add(first);
        sink.Add(second);
        collector.EndKey();
    }

    private static DataTableReader Rows(params (Guid Tenant, string Code)[] rows)
    {
        var table = new DataTable();

        table.Columns.Add("tenant_id", typeof(Guid));
        table.Columns.Add("code", typeof(string));

        foreach (var (tenant, code) in rows)
        {
            table.Rows.Add(tenant, code);
        }

        var reader = table.CreateDataReader();

        reader.Read();

        return reader;
    }
}
