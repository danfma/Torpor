using System;
using System.Threading.Tasks;
using Torpor.Sessions.Loading;
using Torpor.Sql.Binding;
using Torpor.Tests.Conversion.Fakes;

namespace Torpor.Tests.Sessions.Loading;

public sealed class KeyCollectorTests
{
    private static readonly Guid First = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Second = Guid.Parse("00000000-0000-0000-0000-000000000002");

    [Test]
    public async Task CollectsOneProviderValuePerKeyAndBindsOneArray()
    {
        var binder = new RecordingBinder();
        var collector = new KeyCollector(binder);

        BindKey(collector, First);
        BindKey(collector, Second);
        collector.BindArray(new InertParameters());

        await Assert.That(collector.Count).IsEqualTo(2);
        await Assert.That(binder.Calls).HasSingleItem();
        await Assert.That(binder.Calls[0]).IsEqualTo($"AddArray<Guid>({First},{Second})");
    }

    [Test]
    public async Task ReportsTheSlotOfAProviderValue()
    {
        var collector = new KeyCollector(new RecordingBinder());

        BindKey(collector, First);
        BindKey(collector, Second);

        await Assert.That(collector.Batch<Guid>().SlotOf(Second)).IsEqualTo(1);
        await Assert.That(collector.Batch<Guid>().TryGetSlot(Guid.NewGuid(), out _)).IsFalse();
    }

    [Test]
    public async Task RejectsAKeyBoundWithADatabaseType()
    {
        var collector = new KeyCollector(new RecordingBinder());
        var sink = collector.Sink();

        await Assert
            .That(() => sink.AddWithDatabaseType("Draft", "order_status"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("only accepted for composite-key leaves");

        await Assert
            .That(() => sink.AddNullWithDatabaseType("order_status"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("only accepted for composite-key leaves");

        await Assert
            .That(() => sink.AddArrayWithDatabaseType(["Draft"], "order_status"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("does not bind arrays");
    }

    [Test]
    public async Task RejectsAKeyThatBindsTwoValues()
    {
        var collector = new KeyCollector(new RecordingBinder());
        var sink = collector.Sink();

        sink.Add(First);
        sink.Add(Second);

        await Assert
            .That(() => collector.EndKey())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("single-column key");
    }

    [Test]
    public async Task RejectsAKeyThatBindsNothing()
    {
        var collector = new KeyCollector(new RecordingBinder());

        await Assert
            .That(() => collector.EndKey())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("single-column key");
    }

    [Test]
    public async Task RejectsANullKey()
    {
        var collector = new KeyCollector(new RecordingBinder());
        var sink = collector.Sink();

        await Assert
            .That(() => sink.AddNull<Guid>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("single-column key");
    }

    [Test]
    public async Task RejectsTwoKeysWithTheSameProviderValue()
    {
        var collector = new KeyCollector(new RecordingBinder());

        BindKey(collector, First);

        await Assert.That(() => BindKey(collector, First)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task RejectsKeysOfTwoProviderTypes()
    {
        var collector = new KeyCollector(new RecordingBinder());

        BindKey(collector, First);

        await Assert.That(() => BindKey(collector, 5)).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task AKeyWhoseSecondValueIsOfAnotherTypeIsDroppedWhole()
    {
        var binder = new RecordingBinder();
        var collector = new KeyCollector(binder);
        var sink = collector.Sink();

        sink.Add(First);

        await Assert.That(() => sink.Add(5)).Throws<InvalidOperationException>();

        BindKey(collector, Second);
        collector.BindArray(new InertParameters());

        await Assert.That(collector.Count).IsEqualTo(1);
        await Assert.That(binder.Calls[0]).IsEqualTo($"AddArray<Guid>({Second})");
    }

    [Test]
    public async Task UsesTheRealBindersPlaceholders()
    {
        var binder = new RecordingBinder();

        await Assert.That(new KeyCollector(binder).Placeholders).IsEqualTo(binder.Placeholders);
    }

    [Test]
    public async Task APlainSinkStillBindsOneParameterPerValue()
    {
        var binder = new RecordingBinder();
        var sink = binder.Sink();

        sink.Add(First);

        await Assert.That(binder.Calls[0]).IsEqualTo($"Add<Guid>({First})");
    }

    private static void BindKey<T>(KeyCollector collector, T value)
        where T : notnull
    {
        collector.Sink().Add(value);
        collector.EndKey();
    }
}
