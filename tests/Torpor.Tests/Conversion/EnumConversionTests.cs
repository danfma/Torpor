using System;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Conversion.Parcels;

namespace Torpor.Tests.Conversion;

/// <summary>
/// The registrations a generated <c>AddTo</c> makes for an enum stored as an integer, as text or as
/// a native enum (ADR-0021, Decision 2): reading, binding, the nullable twin, and the claim by
/// storage key instead of converter type.
/// </summary>
public sealed class EnumConversionTests
{
    [Test]
    public async Task ATextEnumReadsItsLabelWithTheTypedGetterAndConvertsIt()
    {
        var reader = new ColumnReader("Sad");

        await Assert.That(AsText().Read<Mood>(reader, 0)).IsEqualTo(Mood.Sad);
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("GetString(0)");
    }

    [Test]
    public async Task AnIntegerEnumReadsItsNumberWithTheTypedGetter()
    {
        var reader = new ColumnReader(1);

        await Assert.That(AsInteger().Read<Mood>(reader, 0)).IsEqualTo(Mood.Sad);
        await Assert.That(string.Join(",", reader.Calls)).IsEqualTo("GetInt32(0)");
    }

    [Test]
    public async Task ANullableEnumReadsNullFirstAndConvertsAValue()
    {
        var conversions = AsText();

        await Assert.That(conversions.Read<Mood?>(new ColumnReader(DBNull.Value), 0)).IsNull();
        await Assert
            .That(conversions.Read<Mood?>(new ColumnReader("Happy"), 0))
            .IsEqualTo(Mood.Happy);
    }

    [Test]
    public async Task ATextEnumBindsItsLabelAndANullBindsTheTypedNull()
    {
        var binder = new RecordingBinder();

        AsText().Bind(binder.Sink(), Mood.Sad);
        AsText().BindNullable(binder.Sink(), (Mood?)null);

        await Assert
            .That(string.Join("|", binder.Calls))
            .IsEqualTo("Add<String>(Sad)|AddNull<String>");
    }

    [Test]
    public async Task ANativeEnumReadsAsTextAndBindsWithItsDatabaseType()
    {
        var conversions = Native();
        var reader = new ColumnReader("Happy");
        var binder = new RecordingBinder();

        conversions.Bind(binder.Sink(), Mood.Sad);
        conversions.BindNullable(binder.Sink(), (Mood?)null);
        conversions.Bind(binder.Sink(), (Mood?)Mood.Happy);

        await Assert.That(conversions.Read<Mood>(reader, 0)).IsEqualTo(Mood.Happy);
        await Assert
            .That(string.Join("|", binder.Calls))
            .IsEqualTo(
                "AddWithDatabaseType(Sad,billing.mood)|AddNullWithDatabaseType(billing.mood)|AddWithDatabaseType(Happy,billing.mood)"
            );
    }

    [Test]
    public async Task ANativeNullableEnumReadsNullFirst()
    {
        await Assert.That(Native().Read<Mood?>(new ColumnReader(DBNull.Value), 0)).IsNull();
    }

    [Test]
    public async Task TwoConvertersOfTheSameStorageKeyAreOneClaim()
    {
        var catalog = new MappingCatalog();

        catalog.AddEnumConversion<Mood, string, MoodAsText>("string:Happy,Sad");
        catalog.AddEnumConversion<Mood, string, OtherAssemblysMoodAsText>("string:Happy,Sad");

        var conversions = catalog.BuildConversions();

        await Assert.That(conversions.Read<Mood>(new ColumnReader("Sad"), 0)).IsEqualTo(Mood.Sad);
        await Assert.That(conversions.Read<Mood?>(new ColumnReader("Sad"), 0)).IsEqualTo(Mood.Sad);
    }

    [Test]
    public async Task TwoStorageKeysOfOneEnumAreAmbiguous()
    {
        var catalog = new MappingCatalog();

        catalog.AddEnumConversion<Mood, string, MoodAsText>("string:Happy,Sad");
        catalog.AddEnumConversion<Mood, int, MoodAsInteger>("int32:");

        var conversions = catalog.BuildConversions();

        await Assert
            .That(() => conversions.Read<Mood>(new ColumnReader("Sad"), 0))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous")
            .And.WithMessageContaining("string:Happy,Sad")
            .And.WithMessageContaining("int32:");
    }

    [Test]
    public async Task AnEnumStorageAndAHandWrittenConverterOfTheSameEnumAreAmbiguous()
    {
        var catalog = new MappingCatalog();

        catalog.AddEnumConversion<Mood, string, MoodAsText>("string:Happy,Sad");
        catalog.AddStructConversion<Mood, string, OtherAssemblysMoodAsText>();

        var conversions = catalog.BuildConversions();

        await Assert
            .That(() => conversions.EnsureReadable<Mood>("Mood"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");
    }

    [Test]
    public async Task ANativeAndATextStorageOfOneEnumAreAmbiguous()
    {
        var catalog = new MappingCatalog();

        catalog.AddEnumConversion<Mood, string, MoodAsText>("string:Happy,Sad");
        catalog.AddNativeEnumConversion<Mood, MoodAsText>(
            "native:billing.mood:Happy,Sad",
            "billing.mood"
        );

        await Assert
            .That(() => catalog.BuildConversions().EnsureReadable<Mood>("Mood"))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");
    }

    private static ValueConversions AsText()
    {
        var catalog = new MappingCatalog();

        catalog.AddEnumConversion<Mood, string, MoodAsText>("string:Happy,Sad");

        return catalog.BuildConversions();
    }

    private static ValueConversions AsInteger()
    {
        var catalog = new MappingCatalog();

        catalog.AddEnumConversion<Mood, int, MoodAsInteger>("int32:");

        return catalog.BuildConversions();
    }

    private static ValueConversions Native()
    {
        var catalog = new MappingCatalog();

        catalog.AddNativeEnumConversion<Mood, MoodAsText>(
            "native:billing.mood:Happy,Sad",
            "billing.mood"
        );

        return catalog.BuildConversions();
    }

    public enum Mood
    {
        Happy,
        Sad,
    }

    private sealed class MoodAsText : IValueConverter<Mood, string>
    {
        public static string ToProvider(Mood value) => value.ToString();

        public static Mood FromProvider(string value) => Enum.Parse<Mood>(value);
    }

    private sealed class OtherAssemblysMoodAsText : IValueConverter<Mood, string>
    {
        public static string ToProvider(Mood value) => value.ToString();

        public static Mood FromProvider(string value) => Enum.Parse<Mood>(value);
    }

    private sealed class MoodAsInteger : IValueConverter<Mood, int>
    {
        public static int ToProvider(Mood value) => (int)value;

        public static Mood FromProvider(int value) => (Mood)value;
    }
}
