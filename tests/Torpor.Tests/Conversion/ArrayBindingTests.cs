using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Conversion.Parcels;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Conversion;

/// <summary>
/// An array or a list of a registered type binds as one array of its provider type, converted
/// element by element by the registered converter.
/// </summary>
public sealed class ArrayBindingTests
{
    private static readonly Guid First = Guid.Parse("00000000-0000-4000-8000-000000000001");

    private static readonly Guid Second = Guid.Parse("00000000-0000-4000-8000-000000000002");

    private static readonly ValueConversions Conversions = Registered();

    [Test]
    public async Task AnArrayOfAStructValueObjectBindsItsProviderArray()
    {
        var ids = new ParcelId[] { ParcelId.From(First), ParcelId.From(Second) };

        var calls = Bound(sink => Conversions.Bind(sink, ids));

        await Assert.That(calls).IsEqualTo($"Add<Guid[]>({First};{Second})");
    }

    [Test]
    public async Task AListOfAStructValueObjectBindsItsProviderArray()
    {
        var ids = new List<ParcelId> { ParcelId.From(First) };

        var calls = Bound(sink => Conversions.Bind(sink, ids));

        await Assert.That(calls).IsEqualTo($"Add<Guid[]>({First})");
    }

    [Test]
    public async Task AnEmptyArrayBindsAnEmptyProviderArray()
    {
        var calls = Bound(sink => Conversions.Bind(sink, Array.Empty<ParcelId>()));

        await Assert.That(calls).IsEqualTo("Add<Guid[]>()");
    }

    [Test]
    public async Task ANullArrayOrListBindsTheNullOfTheProviderArray()
    {
        var calls = Bound(sink =>
        {
            Conversions.Bind<ParcelId[]?>(sink, null);
            Conversions.Bind<ParcelId?[]?>(sink, null);
            Conversions.Bind<List<ParcelId>?>(sink, null);
        });

        await Assert.That(calls).IsEqualTo("AddNull<Guid[]>|AddNull<Guid[]>|AddNull<Guid[]>");
    }

    [Test]
    public async Task ANullElementStaysNullInAnArrayOfNullableStructs()
    {
        var ids = new ParcelId?[] { ParcelId.From(First), null };

        var calls = Bound(sink => Conversions.Bind(sink, ids));

        await Assert.That(calls).IsEqualTo($"Add<Nullable`1[]>({First};null)");
    }

    [Test]
    public async Task ANullElementStaysNullInAnArrayOfAClassValueObject()
    {
        var codes = new TrackingCode?[] { TrackingCode.From("PX-9"), null };

        var calls = Bound(sink => Conversions.Bind(sink, codes));

        await Assert.That(calls).IsEqualTo("Add<String[]>(PX-9;null)");
    }

    [Test]
    public async Task ANullElementStaysNullInAListOfNullableStructs()
    {
        var ids = new List<ParcelId?> { null, ParcelId.From(First) };

        var calls = Bound(sink => Conversions.Bind(sink, ids));

        await Assert.That(calls).IsEqualTo($"Add<Nullable`1[]>(null;{First})");
    }

    [Test]
    public async Task ElementsOverAnUnsignedProviderBindItsArray()
    {
        var conversions = Enums(catalog =>
            catalog.AddEnumConversion<Mood, uint, MoodAsUnsigned>("uint")
        );

        var calls = Bound(sink => conversions.Bind(sink, new Mood?[] { Mood.Sad, null }));

        await Assert.That(calls).IsEqualTo("Add<Nullable`1[]>(1;null)");
    }

    [Test]
    public async Task AnArrayOfARegisteredTypeStillReadsThroughTheDriver()
    {
        var ids = new[] { ParcelId.From(First) };
        var reader = new ColumnReader(ids);

        var read = Conversions.Read<ParcelId[]>(reader, 0);

        await Assert.That(read).IsSameReferenceAs(ids);
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("GetFieldValue<ParcelId[]>(0)");
    }

    [Test]
    public async Task AnArrayOfATextEnumBindsItsLabels()
    {
        var conversions = Enums(catalog =>
            catalog.AddEnumConversion<Mood, string, MoodAsText>("text")
        );

        var calls = Bound(sink => conversions.Bind(sink, new[] { Mood.Sad, Mood.Happy }));

        await Assert.That(calls).IsEqualTo("Add<String[]>(Sad;Happy)");
    }

    [Test]
    public async Task AnArrayOfANullableIntegerEnumBindsItsNumbers()
    {
        var conversions = Enums(catalog =>
            catalog.AddEnumConversion<Mood, int, MoodAsInteger>("integer")
        );

        var calls = Bound(sink => conversions.Bind(sink, new Mood?[] { Mood.Sad, null }));

        await Assert.That(calls).IsEqualTo("Add<Nullable`1[]>(1;null)");
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async Task ACollectionOfANativeEnumIsRefusedByName(int form)
    {
        var conversions = Enums(catalog =>
            catalog.AddNativeEnumConversion<Mood, MoodAsText>("native", "billing.mood")
        );

        var binder = new RecordingBinder();

        var binds = new Action[]
        {
            () => conversions.Bind(binder.Sink(), new[] { Mood.Sad }),
            () => conversions.Bind(binder.Sink(), new Mood?[] { Mood.Sad }),
            () => conversions.Bind(binder.Sink(), new List<Mood> { Mood.Sad }),
            () => conversions.Bind(binder.Sink(), new List<Mood?> { Mood.Sad }),
        };

        await Assert
            .That(binds[form])
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(Mood))
            .And.WithMessageContaining("billing.mood")
            .And.WithMessageContaining("not supported yet");

        await Assert.That(binder.Calls).IsEmpty();
    }

    [Test]
    public async Task AnArrayOfAnAmbiguousTypeStillReadsThroughTheDriver()
    {
        var conversions = Enums(catalog =>
        {
            catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
            catalog.AddStructConversion<ParcelId, string, ParcelIdAsTextConverter>();
        });

        var ids = new[] { ParcelId.From(First) };

        var read = conversions.Read<ParcelId[]>(new ColumnReader(ids), 0);

        await Assert.That(read).IsSameReferenceAs(ids);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnArrayOfATypeThatIsAlsoAComponentIsRefusedInEitherOrder(bool componentFirst)
    {
        var conversions = Enums(catalog =>
        {
            if (componentFirst)
            {
                catalog.AddComponent<ParcelId>();
            }

            catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
            catalog.AddComponent<ParcelId>();
        });

        var binder = new RecordingBinder();

        await Assert
            .That(() => conversions.Bind(binder.Sink(), new[] { ParcelId.From(First) }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");

        await Assert
            .That(() => conversions.Bind<ParcelId[]?>(binder.Sink(), null))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");

        await Assert.That(binder.Calls).IsEmpty();
    }

    [Test]
    public async Task ElementsThatCanBeNullOverAnUnknownValueProviderAreRefused()
    {
        var conversions = Enums(catalog =>
        {
            catalog.AddStructConversion<ParcelId, ushort, ParcelIdAsPort>();
            catalog.AddClassConversion<TrackingCode, ushort, TrackingCodeAsPort>();
        });

        var binder = new RecordingBinder();

        await Assert
            .That(() => conversions.Bind(binder.Sink(), new ParcelId?[] { null }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("NULL elements");

        await Assert
            .That(() => conversions.Bind(binder.Sink(), new[] { TrackingCode.From("PX-9") }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("NULL elements");

        conversions.Bind(binder.Sink(), new[] { ParcelId.From(First) });

        await Assert.That(string.Join("|", binder.Calls)).IsEqualTo("Add<UInt16[]>(1)");
    }

    [Test]
    public async Task AnArrayOfAnAmbiguousTypeBindsNothing()
    {
        var conversions = Enums(catalog =>
        {
            catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
            catalog.AddStructConversion<ParcelId, string, ParcelIdAsTextConverter>();
        });

        var binder = new RecordingBinder();

        await Assert
            .That(() => conversions.Bind(binder.Sink(), new[] { ParcelId.From(First) }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");

        await Assert.That(binder.Calls).IsEmpty();
    }

    [Test]
    public async Task AConverterRegisteredForTheArrayItselfWins()
    {
        var conversions = Enums(catalog =>
        {
            catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
            catalog.AddClassConversion<ParcelId[], string, JoinedParcelIds>();
        });

        var calls = Bound(sink => conversions.Bind(sink, new[] { ParcelId.From(First) }));

        await Assert.That(calls).IsEqualTo($"Add<String>({First})");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACollectionOfAByteBackedTypeIsRefused(bool isSigned)
    {
        var conversions = Enums(catalog =>
        {
            if (isSigned)
            {
                catalog.AddEnumConversion<Mood, sbyte, MoodAsSignedByte>("sbyte");
            }
            else
            {
                catalog.AddEnumConversion<Mood, byte, MoodAsByte>("byte");
            }
        });

        var binder = new RecordingBinder();

        await Assert
            .That(() => conversions.Bind(binder.Sink(), new[] { Mood.Sad }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("binary value");

        await Assert.That(binder.Calls).IsEmpty();
    }

    [Test]
    public async Task ACollectionOfANativeEnumStillReadsThroughTheDriver()
    {
        var conversions = Enums(catalog =>
            catalog.AddNativeEnumConversion<Mood, MoodAsText>("native", "billing.mood")
        );

        var reader = new ColumnReader(new[] { Mood.Sad });

        var read = conversions.Read<Mood[]>(reader, 0);

        await Assert.That(read).IsEquivalentTo(new[] { Mood.Sad }, CollectionOrdering.Matching);
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("GetFieldValue<Mood[]>(0)");
    }

    // A provider type missing from the list would silently lose its NULL-able arrays.
    [Test]
    public async Task EveryValueProviderTypeButTheBytesHasAnArrayWithNullElements()
    {
        var supports = typeof(ValueConversions)
            .Assembly.GetType("Torpor.Conversion.Arrays.NullableProviderArray", throwOnError: true)!
            .GetMethod("Supports")!;

        var missing = ProviderTypes
            .All.Where(type => type.IsValueType && type != typeof(byte) && type != typeof(sbyte))
            .Where(type => !(bool)supports.MakeGenericMethod(type).Invoke(null, null)!)
            .ToArray();

        await Assert.That(missing).IsEmpty();
    }

    private static string Bound(Action<Torpor.Sql.Binding.ParameterSink> bind)
    {
        var binder = new RecordingBinder();

        bind(binder.Sink());

        return string.Join("|", binder.Calls);
    }

    private static ValueConversions Enums(Action<MappingCatalog> register)
    {
        var catalog = new MappingCatalog();

        register(catalog);

        return catalog.BuildConversions();
    }

    private static ValueConversions Registered() =>
        Enums(catalog =>
        {
            catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
            catalog.AddClassConversion<TrackingCode, string, TrackingCodeConverter>();
        });

    private sealed class JoinedParcelIds : IValueConverter<ParcelId[], string>
    {
        public static string ToProvider(ParcelId[] value) =>
            string.Join(",", Array.ConvertAll(value, id => id.Value));

        public static ParcelId[] FromProvider(string value) => [ParcelId.From(Guid.Parse(value))];
    }

    private enum Mood
    {
        Happy,
        Sad,
    }

    private sealed class ParcelIdAsPort : IValueConverter<ParcelId, ushort>
    {
        public static ushort ToProvider(ParcelId value) => 1;

        public static ParcelId FromProvider(ushort value) => ParcelId.From(First);
    }

    private sealed class TrackingCodeAsPort : IValueConverter<TrackingCode, ushort>
    {
        public static ushort ToProvider(TrackingCode value) => 1;

        public static TrackingCode FromProvider(ushort value) => TrackingCode.From("PX");
    }

    private sealed class MoodAsText : IValueConverter<Mood, string>
    {
        public static string ToProvider(Mood value) => value.ToString();

        public static Mood FromProvider(string value) => Enum.Parse<Mood>(value);
    }

    private sealed class MoodAsInteger : IValueConverter<Mood, int>
    {
        public static int ToProvider(Mood value) => (int)value;

        public static Mood FromProvider(int value) => (Mood)value;
    }

    private sealed class MoodAsUnsigned : IValueConverter<Mood, uint>
    {
        public static uint ToProvider(Mood value) => (uint)value;

        public static Mood FromProvider(uint value) => (Mood)value;
    }

    private sealed class MoodAsByte : IValueConverter<Mood, byte>
    {
        public static byte ToProvider(Mood value) => (byte)value;

        public static Mood FromProvider(byte value) => (Mood)value;
    }

    private sealed class MoodAsSignedByte : IValueConverter<Mood, sbyte>
    {
        public static sbyte ToProvider(Mood value) => (sbyte)value;

        public static Mood FromProvider(sbyte value) => (Mood)value;
    }
}
