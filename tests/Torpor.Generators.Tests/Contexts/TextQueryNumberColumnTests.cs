using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// Constants against the column types the trading domain has none of: unsigned, floating point and
/// an enum with an obsolete constant. What is accepted compiles; what is refused names no other number.
/// </summary>
public sealed class TextQueryNumberColumnTests
{
    private const string Domain = """
        using System;
        using Torpor.Contexts;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public enum Grade
        {
            Plain,

            [Obsolete("old")]
            Old,
        }

        public sealed class Gauge
        {
            private Guid _id;
            private uint _level;
            private ulong _total;
            private float _ratio;
            private Grade _grade;
            private string _label = "";

            private Gauge() { }
        }

        public sealed class GaugeMapping : ClassMapping<Gauge>
        {
            public GaugeMapping()
            {
                Table("gauges");
                Id<Guid>("_id");
                Field<uint>("_level");
                Field<ulong>("_total");
                Field<float>("_ratio");
                Field<Grade>("_grade");
                Field<string>("_label");
            }
        }

        [Aggregate(typeof(Gauge))]
        public sealed partial class Meters;
        """;

    [Test]
    [Arguments("g.Level == 5U")]
    [Arguments("g.Total == 5UL")]
    [Arguments("g.Ratio < 1.5f")]
    [Arguments("g.Grade == Grade.Old")]
    public async Task AnAcceptedConstantCompilesWithNoWarning(string condition)
    {
        var (_, output) = Run(condition);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("g.Level == -5U", "pass it as a parameter of type 'uint'")]
    [Arguments("g.Level == -2147483648", "pass it as a parameter of type 'uint'")]
    [Arguments("g.Level == -5", "pass it as a parameter of type 'uint'")]
    [Arguments("g.Total == -5", "pass it as a parameter of type 'ulong'")]
    [Arguments("g.Ratio == 0x1F", "pass it as a parameter of type 'float'")]
    [Arguments("g.Total == 0x1F", "write '0x1FUL'")]
    public async Task ARefusedConstantIsToldOnlyWhatCompiles(string condition, string instead)
    {
        var (diagnostics, _) = Run(condition);

        var diagnostic = diagnostics.Single(found =>
            found.Id.StartsWith("TORP", System.StringComparison.Ordinal)
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0092");
        await Assert.That(TextQueryLocations.MessageOf(diagnostic)).Contains("; " + instead + ";");
    }

    [Test]
    [Arguments("g.Total == -5UL")]
    [Arguments("g.Label == \"x\"u8")]
    public async Task AConstantCSharpDoesNotTakeIsTorp0092(string condition)
    {
        var (diagnostics, _) = Run(condition);

        await Assert
            .That(
                diagnostics
                    .Single(found => found.Id.StartsWith("TORP", System.StringComparison.Ordinal))
                    .Id
            )
            .IsEqualTo("TORP0092");
    }

    private static (
        System.Collections.Immutable.ImmutableArray<Microsoft.CodeAnalysis.Diagnostic> Diagnostics,
        Microsoft.CodeAnalysis.Compilation Output
    ) Run(string condition)
    {
        var run = ContextHarness.Run(
            Domain,
            $$""""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            public sealed partial class Meters
            {
                public sealed partial class GaugeRepository
                {
                    [Query("""from g in Gauges where {{condition}} select g""")]
                    public partial ValueTask<IList<Gauge>> Find();
                }
            }
            """"
        );

        return (run.Delivered, run.Output);
    }
}
