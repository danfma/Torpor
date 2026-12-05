using System;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Conversion.Parcels;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Conversion;

/// <summary>
/// <see cref="MappingCatalog"/>'s value conversions (ADR-0006, Decision 5): atomic, idempotent,
/// ambiguous on a conflict, closed to provider types.
/// </summary>
public sealed class ValueConversionRegistrationTests
{
    private static readonly Guid Raw = Guid.Parse("00000000-0000-4000-8000-0000000000aa");

    [Test]
    public async Task AStructConversionOfAProviderTypeIsRejected()
    {
        var catalog = new MappingCatalog();

        await Assert
            .That(() => catalog.AddStructConversion<int, long, IntAsLongConverter>())
            .Throws<ArgumentException>()
            .WithMessageContaining("System.Int32")
            .And.WithMessageContaining("provider type");
    }

    [Test]
    public async Task AClassConversionOfAProviderTypeIsRejected()
    {
        var catalog = new MappingCatalog();

        await Assert
            .That(() => catalog.AddClassConversion<string, string, TrimmedTextConverter>())
            .Throws<ArgumentException>()
            .WithMessageContaining("System.String")
            .And.WithMessageContaining("provider type");
    }

    [Test]
    public async Task AComponentOfAProviderTypeIsRejected()
    {
        var catalog = new MappingCatalog();

        await Assert
            .That(() => catalog.AddComponent<DateTimeOffset>())
            .Throws<ArgumentException>()
            .WithMessageContaining("System.DateTimeOffset")
            .And.WithMessageContaining("provider type");
    }

    [Test]
    public async Task ARejectedRegistrationLeavesNothingBehind()
    {
        var catalog = new MappingCatalog();

        await Assert
            .That(() => catalog.AddStructConversion<int, long, IntAsLongConverter>())
            .Throws<ArgumentException>();

        var reader = new ColumnReader(DBNull.Value);

        await Assert.That(catalog.BuildConversions().Read<int?>(reader, 0)).IsNull();
    }

    [Test]
    public async Task AStructConversionRegistersTheTypeAndItsNullable()
    {
        var conversions = Conversions(catalog =>
            catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>()
        );

        var id = conversions.Read<ParcelId>(new ColumnReader(Raw), 0);
        var lifted = conversions.Read<ParcelId?>(new ColumnReader(Raw), 0);
        var missing = conversions.Read<ParcelId?>(new ColumnReader(DBNull.Value), 0);

        await Assert.That(id).IsEqualTo(ParcelId.From(Raw));
        await Assert.That(lifted).IsEqualTo(ParcelId.From(Raw));
        await Assert.That(missing).IsNull();
    }

    [Test]
    public async Task AClassConversionRegistersTheType()
    {
        var conversions = Conversions(catalog =>
            catalog.AddClassConversion<TrackingCode, string, TrackingCodeConverter>()
        );

        var code = conversions.Read<TrackingCode>(new ColumnReader("PX-1"), 0);

        await Assert.That(code).IsEqualTo(TrackingCode.From("PX-1"));
    }

    [Test]
    public async Task RegisteringTheSamePairTwiceIsANoOp()
    {
        var conversions = Conversions(catalog =>
        {
            catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
            catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
        });

        await Assert
            .That(conversions.Read<ParcelId?>(new ColumnReader(Raw), 0))
            .IsEqualTo(ParcelId.From(Raw));
    }

    [Test]
    public async Task TwoConvertersOfOneTypeMakeItAndItsNullableAmbiguous()
    {
        var conversions = Conversions(catalog =>
        {
            catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
            catalog.AddStructConversion<ParcelId, string, ParcelIdAsTextConverter>();
        });

        await Assert
            .That(() => conversions.Read<ParcelId>(new ColumnReader(Raw), 0))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(ParcelIdConverter))
            .And.WithMessageContaining(nameof(ParcelIdAsTextConverter))
            .And.WithMessageContaining("ambiguous");

        await Assert
            .That(() => conversions.Read<ParcelId?>(new ColumnReader(Raw), 0))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(ParcelIdConverter))
            .And.WithMessageContaining(nameof(ParcelIdAsTextConverter));
    }

    [Test]
    public async Task AmbiguityDoesNotDependOnRegistrationOrderAndAThirdCopyAddsNothing()
    {
        var conversions = Conversions(catalog =>
        {
            catalog.AddStructConversion<ParcelId, string, ParcelIdAsTextConverter>();
            catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();
            catalog.AddStructConversion<ParcelId, string, ParcelIdAsTextConverter>();
        });

        await Assert
            .That(() => conversions.EnsureScalar<ParcelId>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("2 value conversions");
    }

    [Test]
    public async Task AConverterAndAComponentOnOneTypeAreAmbiguous()
    {
        var conversions = Conversions(catalog =>
        {
            catalog.AddComponent<Weight>();
            catalog.AddStructConversion<Weight, long, WeightInGramsConverter>();
        });

        await Assert
            .That(() => conversions.EnsureScalar<Weight?>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(WeightInGramsConverter))
            .And.WithMessageContaining("component")
            .And.WithMessageContaining("ambiguous");
    }

    [Test]
    public async Task AComponentMarksTheTypeAndItsNullableAsMultiColumn()
    {
        var conversions = Conversions(catalog =>
        {
            catalog.AddComponent<Weight>();
            catalog.AddComponent<Weight>();
        });

        await Assert
            .That(() => conversions.Read<Weight>(new ColumnReader(1L), 0))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("multi-column value object");

        await Assert
            .That(() => conversions.EnsureScalar<Weight?>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("multi-column value object");
    }

    [Test]
    public async Task CatalogsDoNotShareConversions()
    {
        new MappingCatalog().AddComponent<Weight>();

        var conversions = Conversions(_ => { });

        await Assert
            .That(conversions.Read<Weight>(new ColumnReader(new Weight(2m, "kg")), 0))
            .IsEqualTo(new Weight(2m, "kg"));
    }

    [Test]
    public async Task TheCompiledCatalogHoldsTheConversions()
    {
        var catalog = new MappingCatalog();

        catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();

        var compiled = CompiledCatalog.Compile(
            catalog,
            new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), new NoopDataSource())
        );

        await Assert
            .That(compiled.Conversions.Read<ParcelId>(new ColumnReader(Raw), 0))
            .IsEqualTo(ParcelId.From(Raw));
    }

    [Test]
    public async Task RegisteringAfterTheBuildDoesNotReachIt()
    {
        var catalog = new MappingCatalog();
        var conversions = catalog.BuildConversions();

        catalog.AddComponent<Weight>();

        await Assert
            .That(conversions.Read<Weight>(new ColumnReader(new Weight(1m, "g")), 0))
            .IsEqualTo(new Weight(1m, "g"));
    }

    private static ValueConversions Conversions(Action<MappingCatalog> register)
    {
        var catalog = new MappingCatalog();

        register(catalog);

        return catalog.BuildConversions();
    }

    private sealed class IntAsLongConverter : IValueConverter<int, long>
    {
        public static long ToProvider(int value) => value;

        public static int FromProvider(long value) => (int)value;
    }

    private sealed class TrimmedTextConverter : IValueConverter<string, string>
    {
        public static string ToProvider(string value) => value.Trim();

        public static string FromProvider(string value) => value;
    }
}
