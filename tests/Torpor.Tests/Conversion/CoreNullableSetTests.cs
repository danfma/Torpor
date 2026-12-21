using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Conversion.Parcels;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Conversion;

/// <summary>
/// The core's nullable set (ADR-0006, Decision 4): exactly 17 <see cref="Nullable{T}"/> types, plus
/// the nullable of every struct value object; any other <see cref="Nullable{T}"/> is rejected
/// before any I/O, naming the type and the remedy.
/// </summary>
public sealed class CoreNullableSetTests
{
    private static readonly ValueConversions Conversions = new MappingCatalog().BuildConversions();

    [Test]
    public async Task TheSetIsExactlyTheSeventeenTypesOfTheAdrs()
    {
        Type[] expected =
        [
            typeof(bool?),
            typeof(byte?),
            typeof(short?),
            typeof(int?),
            typeof(long?),
            typeof(float?),
            typeof(double?),
            typeof(decimal?),
            typeof(char?),
            typeof(Guid?),
            typeof(DateTime?),
            typeof(sbyte?),
            typeof(DateTimeOffset?),
            typeof(DateOnly?),
            typeof(TimeOnly?),
            typeof(TimeSpan?),
            typeof(uint?),
        ];

        await Assert
            .That(CoreNullableConversions.Types.OrderBy(Name).Select(Name))
            .IsEquivalentTo(expected.OrderBy(Name).Select(Name), CollectionOrdering.Matching);
    }

    [Test]
    public async Task EveryTypeOfTheSetIsAScalar()
    {
        Conversions.EnsureScalar<bool?>();
        Conversions.EnsureScalar<byte?>();
        Conversions.EnsureScalar<short?>();
        Conversions.EnsureScalar<int?>();
        Conversions.EnsureScalar<long?>();
        Conversions.EnsureScalar<float?>();
        Conversions.EnsureScalar<double?>();
        Conversions.EnsureScalar<decimal?>();
        Conversions.EnsureScalar<char?>();
        Conversions.EnsureScalar<Guid?>();
        Conversions.EnsureScalar<DateTime?>();
        Conversions.EnsureScalar<sbyte?>();
        Conversions.EnsureScalar<DateTimeOffset?>();
        Conversions.EnsureScalar<DateOnly?>();
        Conversions.EnsureScalar<TimeOnly?>();
        Conversions.EnsureScalar<TimeSpan?>();
        Conversions.EnsureScalar<uint?>();

        await Assert.That(Conversions).IsNotNull();
    }

    [Test]
    public async Task ANullableOutsideTheSetIsNotAScalar()
    {
        await Assert
            .That(() => Conversions.EnsureScalar<ushort?>())
            .Throws<NotSupportedException>()
            .WithMessageContaining("System.UInt16?")
            .And.WithMessageContaining("struct");

        await Assert.That(() => Conversions.EnsureScalar<ulong?>()).Throws<NotSupportedException>();

        await Assert
            .That(() => Conversions.EnsureScalar<DayOfWeek?>())
            .Throws<NotSupportedException>()
            .WithMessageContaining("System.DayOfWeek?");

        await Assert
            .That(() => Conversions.EnsureScalar<BigInteger?>())
            .Throws<NotSupportedException>();
    }

    [Test]
    public async Task AnUnregisteredValueObjectsNullableIsNotAScalar()
    {
        await Assert
            .That(() => Conversions.EnsureScalar<ParcelId?>())
            .Throws<NotSupportedException>()
            .WithMessageContaining(nameof(ParcelId));
    }

    [Test]
    public async Task ARegisteredValueObjectsNullableIsAScalar()
    {
        var catalog = new MappingCatalog();

        catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();

        catalog.BuildConversions().EnsureScalar<ParcelId?>();

        await Assert.That(catalog).IsNotNull();
    }

    [Test]
    public async Task NonNullableTypesAndReferenceTypesAreScalars()
    {
        Conversions.EnsureScalar<int>();
        Conversions.EnsureScalar<uint>();
        Conversions.EnsureScalar<string>();
        Conversions.EnsureScalar<ParcelId>();
        Conversions.EnsureScalar<TrackingCode>();

        await Assert.That(Conversions).IsNotNull();
    }

    [Test]
    public async Task ANullableOfTheSetReadsNullFirst()
    {
        var reader = new ColumnReader(DBNull.Value);

        var value = Conversions.Read<int?>(reader, 0);

        await Assert.That(value).IsNull();
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("IsDBNull(0)");
    }

    [Test]
    public async Task ANullableOfTheSetReadsItsValueWithTheTypedGetter()
    {
        var reader = new ColumnReader(5);

        var value = Conversions.Read<int?>(reader, 0);

        await Assert.That(value).IsEqualTo(5);
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("IsDBNull(0),GetInt32(0)");
    }

    [Test]
    public async Task EachNullableReadsWithTheGetterOfItsType()
    {
        var at = new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero);

        await Assert.That(GetterOf<bool?>(true)).IsEqualTo("GetBoolean");
        await Assert.That(GetterOf<byte?>((byte)1)).IsEqualTo("GetByte");
        await Assert.That(GetterOf<short?>((short)1)).IsEqualTo("GetInt16");
        await Assert.That(GetterOf<long?>(1L)).IsEqualTo("GetInt64");
        await Assert.That(GetterOf<float?>(1f)).IsEqualTo("GetFloat");
        await Assert.That(GetterOf<double?>(1d)).IsEqualTo("GetDouble");
        await Assert.That(GetterOf<decimal?>(1m)).IsEqualTo("GetDecimal");
        await Assert.That(GetterOf<char?>('x')).IsEqualTo("GetChar");
        await Assert.That(GetterOf<Guid?>(Guid.Empty)).IsEqualTo("GetGuid");
        await Assert.That(GetterOf<DateTime?>(DateTime.UnixEpoch)).IsEqualTo("GetDateTime");
        await Assert.That(GetterOf<sbyte?>((sbyte)1)).IsEqualTo("GetFieldValue<SByte>");
        await Assert.That(GetterOf<DateTimeOffset?>(at)).IsEqualTo("GetFieldValue<DateTimeOffset>");
        await Assert
            .That(GetterOf<DateOnly?>(DateOnly.MinValue))
            .IsEqualTo("GetFieldValue<DateOnly>");
        await Assert
            .That(GetterOf<TimeOnly?>(TimeOnly.MinValue))
            .IsEqualTo("GetFieldValue<TimeOnly>");
        await Assert.That(GetterOf<TimeSpan?>(TimeSpan.Zero)).IsEqualTo("GetFieldValue<TimeSpan>");
        await Assert.That(GetterOf<uint?>(5u)).IsEqualTo("GetFieldValue<UInt32>");
    }

    [Test]
    public async Task ANullableOutsideTheSetIsNotReadAtAll()
    {
        var reader = new ColumnReader((ushort)5);

        await Assert
            .That(() => Conversions.Read<ushort?>(reader, 0))
            .Throws<NotSupportedException>()
            .WithMessageContaining("System.UInt16?");

        await Assert.That(reader.Calls).IsEmpty();
    }

    [Test]
    public async Task ANullableOfTheSetBindsItsValueOrATypedNull()
    {
        var binder = new RecordingBinder();
        var sink = binder.Sink();

        Conversions.Bind<int?>(sink, 5);
        Conversions.Bind<int?>(sink, null);
        Conversions.Bind<DateTimeOffset?>(sink, null);
        Conversions.Bind<uint?>(sink, 7u);
        Conversions.Bind<uint?>(sink, null);

        await Assert
            .That(string.Join(",", binder.Calls))
            .IsEqualTo(
                "Add<Int32>(5),AddNull<Int32>,AddNull<DateTimeOffset>,Add<UInt32>(7),AddNull<UInt32>"
            );
    }

    [Test]
    public async Task ANullableOutsideTheSetBindsNothing()
    {
        var binder = new RecordingBinder();
        var sink = binder.Sink();

        await Assert
            .That(() => Conversions.Bind<ushort?>(sink, (ushort)5))
            .Throws<NotSupportedException>()
            .WithMessageContaining("System.UInt16?");

        await Assert
            .That(() => Conversions.Bind<ushort?>(sink, null))
            .Throws<NotSupportedException>();

        await Assert.That(binder.Calls).IsEmpty();
    }

    private static string GetterOf<T>(object value)
    {
        var reader = new ColumnReader(value);

        Conversions.Read<T>(reader, 0);

        return reader.Calls[^1][..reader.Calls[^1].IndexOf('(', StringComparison.Ordinal)];
    }

    private static string Name(Type type) => type.FullName!;
}
