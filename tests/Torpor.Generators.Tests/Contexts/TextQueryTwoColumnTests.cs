using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// Functions that read two columns, over the shapes the trading domain has one of: two nullable
/// texts and two enums with no converter of their own.
/// </summary>
public sealed class TextQueryTwoColumnTests
{
    private const string Domain = """
        using System;
        using Torpor.Contexts;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public enum Grade
        {
            Low,
            High,
        }

        public sealed class Gauge
        {
            private Guid _id;
            private string? _first;
            private string? _second;
            private Grade _grade;
            private Grade _former;

            private Gauge() { }
        }

        public sealed class GaugeMapping : ClassMapping<Gauge>
        {
            public GaugeMapping()
            {
                Table("gauges");
                Id<Guid>("_id");
                Field<string?>("_first");
                Field<string?>("_second");
                Field<Grade>("_grade");
                Field<Grade>("_former");
            }
        }

        [Aggregate(typeof(Gauge))]
        public sealed partial class Meters;
        """;

    /// <summary>Which of the two is null decides the rows, and no one test says it.</summary>
    [Test]
    [Arguments("!starts_with(g.First, g.Second)")]
    [Arguments("!like(g.First, g.Second)")]
    [Arguments("!g.First.Contains(g.Second)")]
    [Arguments("!g.First.EndsWith(lower(g.Second))")]
    public async Task ABuiltInThatReadsTwoNullableColumnsIsNotWarned(string condition)
    {
        var diagnostics = Reported(condition);

        await Assert.That(diagnostics).IsEmpty();
    }

    /// <summary>The control of the test above: the same shape over one column is warned.</summary>
    [Test]
    [Arguments("!starts_with(g.First, g.First)")]
    [Arguments("!like(g.Second, \"x\")")]
    public async Task ABuiltInThatReadsOneNullableColumnIsWarned(string condition)
    {
        var diagnostics = Reported(condition);

        await Assert
            .That(string.Join(" ", diagnostics.Select(found => found.Id)))
            .IsEqualTo("TORP0230");
    }

    [Test]
    [Arguments("coalesce(g.Grade, g.Former) == Grade.Low", "g.Former")]
    [Arguments(
        "coalesce(g.Grade, coalesce(g.Former, Grade.Low)) == Grade.Low",
        "coalesce(g.Former, Grade.Low)"
    )]
    public async Task ASecondColumnBesideAnEnumIsToldWhy(string condition, string second)
    {
        var refusal = Reported(condition).Single();

        await Assert.That(refusal.Id).IsEqualTo("TORP0094");

        await Assert
            .That(refusal.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo(
                $"Query: argument 2 of 'coalesce' is '{second}', but the first is an enum, stored by name or by number as its mapping says, and the build does not check that two columns store it alike; give it a parameter or a constant, which are bound as the first is"
            );
    }

    private static ImmutableArray<Diagnostic> Reported(string condition)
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

        return
        [
            .. run.Delivered.Where(found =>
                found.Id.StartsWith("TORP", System.StringComparison.Ordinal)
            ),
        ];
    }
}
