using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;
using CoreProviderTypes = Torpor.Conversion.ProviderTypes;
using GeneratorProviderTypes = Torpor.Generators.Mapping.Reading.ProviderTypes;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The generated <c>AddTo</c> registers the value conversions of its assembly (ADR-0006,
/// Decision 5): one per distinct (domain type, provider type, converter) triple, keyed by the
/// converter's domain type, never a provider type, and one component mark per component type that
/// is not a provider type.
/// </summary>
public sealed class ValueConversionRegistryTests
{
    private const string Domain = """
        // Fields only the generated accessors touch.
        #pragma warning disable CS0169, CS0414, CS0649

        using System;

        namespace Shop;

        public readonly record struct ParcelId(Guid Value);

        public sealed record TrackingCode(string Value);

        public enum Grade { Low, High }

        public enum WeightUnit { Gram, Kilogram }

        public readonly record struct Weight(decimal Amount, WeightUnit Unit);

        public sealed class Parcel
        {
            private ParcelId _id;
            private ParcelId? _parentId;
            private TrackingCode _code = null!;
            private TrackingCode? _previousCode;
            private Grade _grade;
            private sbyte _priority;
            private Guid _batch;
            private Weight _weight;
        }

        public sealed class Crate
        {
            private ParcelId _id;
            private Weight _weight;
        }
        """;

    private const string Mappings = """
        using System;
        using Shop;
        using Torpor.Conversion;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class ParcelIdConverter : IValueConverter<ParcelId, Guid>
        {
            public static Guid ToProvider(ParcelId value) => value.Value;

            public static ParcelId FromProvider(Guid value) => new(value);
        }

        public sealed class TrackingCodeConverter : IValueConverter<TrackingCode, string>
        {
            public static string ToProvider(TrackingCode value) => value.Value;

            public static TrackingCode FromProvider(string value) => new(value);
        }

        public sealed class GradeConverter : IValueConverter<Grade, string>
        {
            public static string ToProvider(Grade value) => value.ToString();

            public static Grade FromProvider(string value) => Enum.Parse<Grade>(value);
        }

        public sealed class WeightUnitConverter : IValueConverter<WeightUnit, string>
        {
            public static string ToProvider(WeightUnit value) => value.ToString();

            public static WeightUnit FromProvider(string value) => Enum.Parse<WeightUnit>(value);
        }

        public sealed class PriorityConverter : IValueConverter<sbyte, short>
        {
            public static short ToProvider(sbyte value) => value;

            public static sbyte FromProvider(short value) => (sbyte)value;
        }

        public sealed class BatchConverter : IValueConverter<Guid, string>
        {
            public static string ToProvider(Guid value) => value.ToString();

            public static Guid FromProvider(string value) => Guid.Parse(value);
        }

        public sealed class ParcelMapping : ClassMapping<Parcel>
        {
            public ParcelMapping()
            {
                Table("parcels");
                Id<ParcelId>("_id").ConvertedBy<ParcelIdConverter, Guid>();
                Field<ParcelId?>("_parentId").ConvertedBy<ParcelIdConverter, ParcelId, Guid>();
                Field<TrackingCode>("_code").ConvertedBy<TrackingCodeConverter, string>();
                Field<TrackingCode?>("_previousCode")
                    .ConvertedBy<TrackingCodeConverter, TrackingCode, string>();
                Field<Grade>("_grade").ConvertedBy<GradeConverter, string>();
                Field<sbyte>("_priority").ConvertedBy<PriorityConverter, short>();
                Field<Guid>("_batch").ConvertedBy<BatchConverter, string>();
                Component<Weight>("_weight", weight =>
                {
                    weight.Property(value => value.Amount);
                    weight.Property(value => value.Unit).ConvertedBy<WeightUnitConverter, string>();
                });
            }
        }

        public sealed class CrateMapping : ClassMapping<Crate>
        {
            public CrateMapping()
            {
                Table("crates");
                Id<ParcelId>("_id").ConvertedBy<ParcelIdConverter, Guid>();
                Component<Weight>("_weight", weight =>
                {
                    weight.Property(value => value.Amount);
                    weight.Property(value => value.Unit).ConvertedBy<WeightUnitConverter, string>();
                });
            }
        }
        """;

    [Test]
    public async Task TheRegistryCompilesWithoutDiagnostics()
    {
        var (run, output) = Run();

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task AStructValueObjectIsRegisteredOnceByItsConvertersDomainType()
    {
        // The Id of two mappings and the lifted ParcelId? field share one registration.
        var lines = ConversionLines(Registry());

        await Assert
            .That(lines.Count(line => line.Contains("ParcelIdConverter", StringComparison.Ordinal)))
            .IsEqualTo(1);

        await Assert
            .That(lines)
            .Contains(
                "catalog.AddStructConversion<global::Shop.ParcelId, global::System.Guid, "
                    + "global::Shop.Persistence.ParcelIdConverter>();"
            );
    }

    [Test]
    public async Task AClassValueObjectIsRegisteredOnceAsAClassConversion()
    {
        var lines = ConversionLines(Registry());

        await Assert
            .That(
                lines.Count(line =>
                    line.Contains("TrackingCodeConverter", StringComparison.Ordinal)
                )
            )
            .IsEqualTo(1);

        await Assert
            .That(lines)
            .Contains(
                "catalog.AddClassConversion<global::Shop.TrackingCode, string, "
                    + "global::Shop.Persistence.TrackingCodeConverter>();"
            );
    }

    [Test]
    public async Task EnumsAndComponentColumnsRegisterTheirConverters()
    {
        var lines = ConversionLines(Registry());

        await Assert
            .That(lines)
            .Contains(
                "catalog.AddStructConversion<global::Shop.Grade, string, "
                    + "global::Shop.Persistence.GradeConverter>();"
            );

        await Assert
            .That(lines)
            .Contains(
                "catalog.AddStructConversion<global::Shop.WeightUnit, string, "
                    + "global::Shop.Persistence.WeightUnitConverter>();"
            );
    }

    [Test]
    public async Task AConverterOfAProviderTypeIsNeverRegistered()
    {
        var registry = Registry();

        await Assert.That(registry).DoesNotContain("PriorityConverter");
        await Assert.That(registry).DoesNotContain("BatchConverter");
    }

    [Test]
    public async Task AComponentTypeIsMarkedOnce()
    {
        var lines = ConversionLines(Registry());

        await Assert
            .That(
                lines.Where(line =>
                    line.StartsWith("catalog.AddComponent<", StringComparison.Ordinal)
                )
            )
            .IsEquivalentTo(
                ["catalog.AddComponent<global::Shop.Weight>();"],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task RegistrationsAreSortedSoTheRegistryIsStable()
    {
        var conversions = ConversionLines(Registry())
            .Where(line => !line.StartsWith("catalog.Add<", StringComparison.Ordinal))
            .ToList();

        var sorted = conversions.Order(StringComparer.Ordinal);

        await Assert.That(conversions.Count).IsEqualTo(5);
        await Assert.That(string.Join("\n", conversions)).IsEqualTo(string.Join("\n", sorted));
    }

    [Test]
    public async Task AConverterOfANullableDomainIsRejectedAndNeverRegistered()
    {
        // A Nullable<X> domain only comes from the instance ConvertedBy on a nullable field.
        const string domain = """
            #pragma warning disable CS0169

            namespace Shop;

            public sealed class Meter
            {
                private System.Guid _id;
                private int? _reading;
            }
            """;

        const string mapping = """
            using Shop;
            using Torpor.Conversion;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            #pragma warning disable CS8714
            public sealed class ReadingConverter : IValueConverter<int?, string>
            {
                public static string ToProvider(int? value) => value.ToString()!;

                public static int? FromProvider(string value) => int.Parse(value);
            }
            #pragma warning restore CS8714

            public sealed class MeterMapping : ClassMapping<Meter>
            {
                public MeterMapping()
                {
                    Table("meters");
                    Id<System.Guid>("_id");
                    Field<int?>("_reading").ConvertedBy<ReadingConverter, string>();
                }
            }
            """;

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationWithDomainSources(mapping, domain),
                out _,
                out _
            );

        var run = driver.GetRunResult();
        var generated = string.Join("\n", run.GeneratedTrees.Select(tree => tree.ToString()));

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id))
            .IsEquivalentTo(["TORP0021"], CollectionOrdering.Matching);

        await Assert.That(generated).DoesNotContain("ReadingConverter");
    }

    [Test]
    public async Task AComponentOfAProviderTypeIsNeverMarked()
    {
        // AddComponent of a provider type would throw at SessionFactory.Create, as a converter of
        // one would; the component still maps its columns.
        const string domain = """
            #pragma warning disable CS0169

            namespace Shop;

            public sealed class Shift
            {
                private System.Guid _id;
                private System.TimeSpan _length;
            }
            """;

        const string mapping = """
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class ShiftMapping : ClassMapping<Shift>
            {
                public ShiftMapping()
                {
                    Table("shifts");
                    Id<System.Guid>("_id");
                    Component<System.TimeSpan>("_length", length => length.Field<long>("_ticks"));
                }
            }
            """;

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationWithDomainSources(mapping, domain),
                out var output,
                out _
            );

        var run = driver.GetRunResult();

        await Assert
            .That(string.Join(" | ", run.Diagnostics.Select(diagnostic => diagnostic.ToString())))
            .IsEmpty();

        var registry = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("TorporMappings.g.cs", StringComparison.Ordinal)
            )
            .ToString();

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(registry).Contains("catalog.Add<");
        await Assert.That(registry).DoesNotContain("AddComponent");
    }

    [Test]
    public async Task TheGeneratorsProviderTypesEqualTheCores()
    {
        var core = CoreProviderTypes.All.Select(type => type.FullName!).Order();

        await Assert
            .That(GeneratorProviderTypes.FullNames.Order())
            .IsEquivalentTo(core, CollectionOrdering.Matching);
        await Assert.That(GeneratorProviderTypes.FullNames.Count).IsEqualTo(19);
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) Run()
    {
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationWithDomainSources(Mappings, Domain),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static string Registry() =>
        Run()
            .Run.GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("TorporMappings.g.cs", StringComparison.Ordinal)
            )
            .ToString();

    /// <summary>The <c>catalog.…</c> statements of <c>AddTo</c>, one per line, trimmed.</summary>
    private static List<string> ConversionLines(string registry) =>
        registry
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => Regex.IsMatch(line, @"^catalog\.Add\w*<"))
            .ToList();

    private static List<string> WarningsAndErrors(Compilation output) =>
        output
            .GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
            .Select(diagnostic => diagnostic.ToString())
            .ToList();
}
