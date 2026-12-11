using System;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Conversion.Parcels;

namespace Torpor.Tests.Conversion;

/// <summary>
/// <see cref="ValueConversions.TryReadScalar{T}"/>: the scalar materializer's read, which asks for
/// NULL exactly once whatever <c>T</c> is, and leaves what a NULL means to the materializer.
/// </summary>
public sealed class ScalarReadTests
{
    private static readonly Guid Raw = Guid.Parse("00000000-0000-4000-8000-0000000000cc");

    private static readonly ValueConversions Conversions = Registered();

    [Test]
    public async Task ANonNullableValueTypeReportsNullWithoutReadingIt()
    {
        var reader = new ColumnReader(DBNull.Value);

        var found = Conversions.TryReadScalar<int>(reader, 0, out var value);

        await Assert.That(found).IsFalse();
        await Assert.That(value).IsEqualTo(0);
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("IsDBNull(0)");
    }

    [Test]
    public async Task ANonNullableValueTypeReadsItsValue()
    {
        var reader = new ColumnReader(5);

        var found = Conversions.TryReadScalar<int>(reader, 0, out var value);

        await Assert.That(found).IsTrue();
        await Assert.That(value).IsEqualTo(5);
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("IsDBNull(0),GetInt32(0)");
    }

    [Test]
    public async Task ANullableOfTheSetAsksForNullOnce()
    {
        var missing = new ColumnReader(DBNull.Value);
        var present = new ColumnReader(5);

        var foundMissing = Conversions.TryReadScalar<int?>(missing, 0, out var none);
        var foundPresent = Conversions.TryReadScalar<int?>(present, 0, out var five);

        await Assert.That(foundMissing).IsFalse();
        await Assert.That(none).IsNull();
        await Assert.That(string.Join(",", missing.Calls)).IsEqualTo("IsDBNull(0)");
        await Assert.That(foundPresent).IsTrue();
        await Assert.That(five).IsEqualTo(5);
        await Assert.That(string.Join(",", present.Calls)).IsEqualTo("IsDBNull(0),GetInt32(0)");
    }

    [Test]
    public async Task AValueObjectsNullableAsksForNullOnce()
    {
        var reader = new ColumnReader(DBNull.Value);

        var found = Conversions.TryReadScalar<ParcelId?>(reader, 0, out var value);

        await Assert.That(found).IsFalse();
        await Assert.That(value).IsNull();
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("IsDBNull(0)");
    }

    [Test]
    public async Task AValueObjectReadsThroughItsConverter()
    {
        var reader = new ColumnReader(Raw);

        var found = Conversions.TryReadScalar<ParcelId>(reader, 0, out var value);

        await Assert.That(found).IsTrue();
        await Assert.That(value).IsEqualTo(ParcelId.From(Raw));
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("IsDBNull(0),GetGuid(0)");
    }

    [Test]
    public async Task AReferenceTypeReportsNullWithoutReadingIt()
    {
        var missing = new ColumnReader(DBNull.Value);
        var present = new ColumnReader("PX-1");

        var foundMissing = Conversions.TryReadScalar<string>(missing, 0, out var none);
        var foundCode = Conversions.TryReadScalar<TrackingCode>(present, 0, out var code);

        await Assert.That(foundMissing).IsFalse();
        await Assert.That(none).IsNull();
        await Assert.That(string.Join(",", missing.Calls)).IsEqualTo("IsDBNull(0)");
        await Assert.That(foundCode).IsTrue();
        await Assert.That(code).IsEqualTo(TrackingCode.From("PX-1"));
    }

    [Test]
    public async Task AComponentThrowsOnANullAsOnAValue()
    {
        await Assert
            .That(() => Conversions.TryReadScalar<Weight>(new ColumnReader(DBNull.Value), 0, out _))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("multi-column value object");

        await Assert
            .That(() => Conversions.TryReadScalar<Weight>(new ColumnReader(1L), 0, out _))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("multi-column value object");

        await Assert
            .That(() =>
                Conversions.TryReadScalar<Weight?>(new ColumnReader(DBNull.Value), 0, out _)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("multi-column value object");
    }

    [Test]
    public async Task AnAmbiguousTypeThrowsOnANullAsOnAValue()
    {
        var ambiguous = Ambiguous();

        await Assert
            .That(() => ambiguous.TryReadScalar<ParcelId>(new ColumnReader(DBNull.Value), 0, out _))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");

        await Assert
            .That(() => ambiguous.TryReadScalar<ParcelId>(new ColumnReader(Raw), 0, out _))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");

        await Assert
            .That(() =>
                ambiguous.TryReadScalar<TrackingCode>(new ColumnReader(DBNull.Value), 0, out _)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");
    }

    [Test]
    public async Task ANullReaderIsRejectedForEveryType()
    {
        await Assert
            .That(() => Conversions.TryReadScalar<int>(null!, 0, out _))
            .Throws<ArgumentNullException>();

        await Assert
            .That(() => Conversions.TryReadScalar<int?>(null!, 0, out _))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ANullableOutsideTheSetIsNotReadAtAll()
    {
        var reader = new ColumnReader((ushort)5);

        await Assert
            .That(() => Conversions.TryReadScalar<ushort?>(reader, 0, out _))
            .Throws<NotSupportedException>();

        await Assert.That(reader.Calls).IsEmpty();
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
        catalog.AddClassConversion<TrackingCode, string, TrackingCodeConverter>();
        catalog.AddClassConversion<TrackingCode, string, UpperTrackingCodeConverter>();

        return catalog.BuildConversions();
    }
}
