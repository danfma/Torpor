using System;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Conversion.Parcels;

namespace Torpor.Tests.Conversion;

/// <summary>
/// Reading and binding through <see cref="ValueConversions"/>: a hit converts through the
/// registered converter, a miss reads or binds the type as is (ADR-0006, Decisions 4 and 5).
/// </summary>
public sealed class ValueConversionsTests
{
    private static readonly Guid Raw = Guid.Parse("00000000-0000-4000-8000-0000000000bb");

    private static readonly ValueConversions Conversions = Registered();

    [Test]
    public async Task AProviderTypeReadsWithItsTypedGetter()
    {
        var number = new ColumnReader(7);
        var text = new ColumnReader("seven");

        await Assert.That(Conversions.Read<int>(number, 0)).IsEqualTo(7);
        await Assert.That(Conversions.Read<string>(text, 0)).IsEqualTo("seven");
        await Assert.That(string.Join(",", number.Calls)).IsEqualTo("GetInt32(0)");
        await Assert.That(string.Join(",", text.Calls)).IsEqualTo("GetString(0)");
    }

    [Test]
    public async Task AnUnregisteredTypeReadsThroughGetFieldValue()
    {
        var reader = new ColumnReader(DayOfWeek.Friday);

        await Assert.That(Conversions.Read<DayOfWeek>(reader, 0)).IsEqualTo(DayOfWeek.Friday);
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("GetFieldValue<DayOfWeek>(0)");
    }

    [Test]
    public async Task AStructValueObjectReadsItsProviderValueWithTheTypedGetter()
    {
        var reader = new ColumnReader(Raw);

        await Assert.That(Conversions.Read<ParcelId>(reader, 0)).IsEqualTo(ParcelId.From(Raw));
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("GetGuid(0)");
    }

    [Test]
    public async Task ANullableStructValueObjectReadsNullFirst()
    {
        var reader = new ColumnReader(DBNull.Value);

        await Assert.That(Conversions.Read<ParcelId?>(reader, 0)).IsNull();
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("IsDBNull(0)");
    }

    [Test]
    public async Task AClassValueObjectReadsItsProviderValue()
    {
        var reader = new ColumnReader("PX-9");

        await Assert
            .That(Conversions.Read<TrackingCode>(reader, 0))
            .IsEqualTo(TrackingCode.From("PX-9"));
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("GetString(0)");
    }

    [Test]
    public async Task ReadRejectsANullReader()
    {
        await Assert.That(() => Conversions.Read<int>(null!, 0)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task AProviderTypeOrAnUnregisteredTypeBindsAsIs()
    {
        var binder = new RecordingBinder();
        var sink = binder.Sink();

        Conversions.Bind(sink, 5);
        Conversions.Bind(sink, 5u);
        Conversions.Bind(sink, "five");
        Conversions.Bind<string?>(sink, null);

        await Assert
            .That(string.Join(",", binder.Calls))
            .IsEqualTo("Add<Int32>(5),Add<UInt32>(5),Add<String>(five),AddNull<String>");
    }

    [Test]
    public async Task AStructValueObjectBindsItsProviderValueOrAProviderTypedNull()
    {
        var binder = new RecordingBinder();
        var sink = binder.Sink();

        Conversions.Bind(sink, ParcelId.From(Raw));
        Conversions.Bind<ParcelId?>(sink, ParcelId.From(Raw));
        Conversions.Bind<ParcelId?>(sink, null);

        await Assert
            .That(string.Join(",", binder.Calls))
            .IsEqualTo($"Add<Guid>({Raw}),Add<Guid>({Raw}),AddNull<Guid>");
    }

    [Test]
    public async Task AClassValueObjectBindsItsProviderValueOrAProviderTypedNull()
    {
        var binder = new RecordingBinder();
        var sink = binder.Sink();

        Conversions.Bind(sink, TrackingCode.From("PX-9"));
        Conversions.Bind<TrackingCode?>(sink, null);

        await Assert
            .That(string.Join(",", binder.Calls))
            .IsEqualTo("Add<String>(PX-9),AddNull<String>");
    }

    [Test]
    public async Task TheStructOverloadBindsTheUnderlyingValueOrItsNull()
    {
        var binder = new RecordingBinder();
        var sink = binder.Sink();

        Conversions.BindNullable<int>(sink, 5);
        Conversions.BindNullable<int>(sink, null);
        Conversions.BindNullable<uint>(sink, 5u);
        Conversions.BindNullable<uint>(sink, null);
        Conversions.BindNullable<ParcelId>(sink, ParcelId.From(Raw));
        Conversions.BindNullable<ParcelId>(sink, null);

        await Assert
            .That(string.Join(",", binder.Calls))
            .IsEqualTo(
                "Add<Int32>(5),AddNull<Int32>,Add<UInt32>(5),AddNull<UInt32>,"
                    + $"Add<Guid>({Raw}),AddNull<Guid>"
            );
    }

    [Test]
    public async Task AComponentOrAnAmbiguousTypeBindsNothing()
    {
        var binder = new RecordingBinder();
        var sink = binder.Sink();
        var weight = new Weight(1m, "kg");

        await Assert
            .That(() => Conversions.Bind(sink, weight))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("multi-column value object");

        await Assert
            .That(() => Conversions.BindNullable<Weight>(sink, null))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("multi-column value object");

        await Assert
            .That(() => Ambiguous().BindNullable<ParcelId>(sink, null))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");

        await Assert.That(binder.Calls).IsEmpty();
    }

    [Test]
    public async Task EnsureReadableAcceptsEveryTypeThatReads()
    {
        Conversions.EnsureReadable<ParcelId>("Parcel");
        Conversions.EnsureReadable<TrackingCode>("Code");
        Conversions.EnsureReadable<DayOfWeek>("Day");
        Conversions.EnsureReadable<int?>("Count");

        await Assert.That(Conversions).IsNotNull();
    }

    [Test]
    public async Task EnsureReadableNamesTheMemberOfAComponent()
    {
        await Assert
            .That(() => Conversions.EnsureReadable<Weight>("Total"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'Total'")
            .And.WithMessageContaining("multi-column value object");
    }

    [Test]
    public async Task EnsureReadableNamesTheMemberAndBothRegistrationsOfAnAmbiguousType()
    {
        await Assert
            .That(() => Ambiguous().EnsureReadable<ParcelId?>("Parent"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'Parent'")
            .And.WithMessageContaining(nameof(ParcelIdConverter))
            .And.WithMessageContaining(nameof(ParcelIdAsTextConverter));
    }

    [Test]
    public async Task EnsureReadableRejectsANullableOutsideTheSet()
    {
        await Assert
            .That(() => Conversions.EnsureReadable<ushort?>("Count"))
            .Throws<NotSupportedException>()
            .WithMessageContaining("'Count'")
            .And.WithMessageContaining("System.UInt16?");
    }

    [Test]
    public async Task EnsureReadableRejectsAMissingMemberName()
    {
        await Assert.That(() => Conversions.EnsureReadable<int>(" ")).Throws<ArgumentException>();
    }

    private static ValueConversions Registered()
    {
        var catalog = new MappingCatalog();

        catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
        catalog.AddClassConversion<TrackingCode, string, TrackingCodeConverter>();
        catalog.AddComponent<Weight>();

        return catalog.BuildConversions();
    }

    private static ValueConversions Ambiguous()
    {
        var catalog = new MappingCatalog();

        catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
        catalog.AddStructConversion<ParcelId, string, ParcelIdAsTextConverter>();

        return catalog.BuildConversions();
    }
}
