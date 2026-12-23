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

            [Obsolete("gone", true)]
            Gone,

            [Obsolete("named", DiagnosticId = "OLD001")]
            Named,

            [System.Diagnostics.CodeAnalysis.Experimental("EXP001")]
            Tried,

            Below = -1,
        }

        public enum Word
        {
            @default,
        }

        public sealed class Gauge
        {
            private Guid _id;
            private uint _level;
            private ulong _total;
            private float _ratio;
            private int _count;
            private long _long;
            private decimal _money;
            private Grade _grade;
            private Word _word;
            private bool _on;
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
                Field<int>("_count");
                Field<long>("_long");
                Field<decimal>("_money");
                Field<Grade>("_grade");
                Field<Word>("_word");
                Field<bool>("_on");
                Field<string>("_label");
            }
        }

        [Aggregate(typeof(Gauge))]
        public sealed partial class Meters;
        """;

    [Test]
    [Arguments("g.Level == 5U")]
    [Arguments("g.Total == 5UL")]
    [Arguments("g.Total == 5ul")]
    [Arguments("g.Total == 5lu")]
    [Arguments("g.Long == 5l")]
    [Arguments("g.Ratio < 1.5f")]
    [Arguments("g.Grade == Grade.Old")]
    [Arguments("g.Grade == Grade.Gone")]
    [Arguments("g.Grade == Grade.Named")]
    [Arguments("g.Grade == Grade.Tried")]
    [Arguments("g.Grade == Grade.Below")]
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
    [Arguments("g.Money == - 0xFF", "pass it as a parameter of type 'decimal'")]
    [Arguments("g.Ratio == - 0x1F", "pass it as a parameter of type 'float'")]
    [Arguments("g.Money == -/*c*/0b1", "pass it as a parameter of type 'decimal'")]
    [Arguments("g.Money == 1e300", "pass it as a parameter of type 'decimal'")]
    [Arguments("g.Ratio == 1e300", "pass it as a parameter of type 'float'")]
    [Arguments("g.Count == -2147483648u", "pass it as a parameter of type 'int'")]
    [Arguments("g.Money == - 5", "write '-5m'")]
    [Arguments("g.Ratio == 16777217", "pass it as a parameter of type 'float'")]
    [Arguments("g.Ratio == 16777217.0", "pass it as a parameter of type 'float'")]
    [Arguments("g.Money == 1e-40", "pass it as a parameter of type 'decimal'")]
    [Arguments("g.Ratio == 1e-50", "pass it as a parameter of type 'float'")]
    [Arguments("g.Ratio == 0.1", "write '0.1f'")]
    [Arguments("g.Long == 3000000000", "write '3000000000L'")]
    [Arguments("g.Word == \"x\"", "write a constant of the enum, such as 'Word.@default'")]
    [Arguments("g.On < true", "write '==' or '!='")]
    [Arguments(
        "g.Grade == global::Shop.Persistence.Grade.Old",
        "write the name without 'global::'"
    )]
    [Arguments("g.Long == 5U", "write '5L'")]
    [Arguments("g.Total == 5L", "write '5UL'")]
    [Arguments("g.Money == 5000000000L", "write '5000000000m'")]
    [Arguments("g.Money == 10000000000000000000UL", "write '10000000000000000000m'")]
    [Arguments("g.Label == default", "write the value itself, or 'null'")]
    [Arguments("g.Count != default", "write the value itself, or 'null'")]
    public async Task ARefusedConstantIsToldOnlyWhatCompiles(string condition, string instead)
    {
        var (diagnostics, _) = Run(condition);

        var diagnostic = diagnostics.Single(found =>
            found.Id.StartsWith("TORP", System.StringComparison.Ordinal)
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0092");
        await Assert.That(TextQueryLocations.MessageOf(diagnostic)).Contains("; " + instead);
    }

    [Test]
    [Arguments("g.Total == -5UL")]
    [Arguments("g.Long == -9223372036854775808UL")]
    [Arguments("g.Count == -0x80000000")]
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

    /// <summary>A <c>u</c> suffix makes the negated number a long, whatever its digits.</summary>
    [Test]
    public async Task ANegatedUnsignedNumberIsALongThatALongColumnTakes()
    {
        var (_, output) = Run("g.Long == -2147483648u");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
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
