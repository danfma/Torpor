using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Torpor.Generators.Contexts;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// The columns a context offers a signature query, held against the fields the mapping pipeline
/// writes in <c>&lt;Stem&gt;Columns</c>: both consume the mapping's single criteria list, and a
/// query that names a column the class does not have would not compile.
/// </summary>
public sealed partial class ColumnsShapeTests
{
    private const string EveryEntity = """
        using Shop;
        using Torpor.Contexts;

        namespace Shop.Persistence;

        #pragma warning disable TORP0075
        [Aggregate(typeof(Order))]
        [Aggregate(typeof(Customer))]
        [Aggregate(typeof(OrderLine))]
        [Aggregate(typeof(OrderEvent))]
        [Aggregate(typeof(OrderRemark))]
        [Aggregate(typeof(Attachment))]
        [Aggregate(typeof(Person))]
        public sealed partial class Everything;
        """;

    [Test]
    public async Task TheComparableColumnsOfAContextAreTheFieldsTheColumnsClassDeclares()
    {
        var (run, _) = ContextHarness.Run(ContextSources.PersonMapping, EveryEntity);
        var result = run.Results.Single();

        var entities = result
            .TrackedSteps[ContextPipeline.SelectStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Value)
            .OfType<ContextSelection>()
            .SelectMany(selection => selection.Aggregates)
            .Select(aggregate => aggregate.Entity)
            .OfType<ContextEntity>()
            .ToList();

        var offered = entities
            .SelectMany(entity =>
                entity
                    .Columns.Where(column => column.IsComparable)
                    .Select(column => $"{entity.ColumnsType}.{column.Name}: {column.ValueType}")
            )
            .Order(StringComparer.Ordinal)
            .ToList();

        var declared = result
            .GeneratedSources.Where(source =>
                source.HintName.EndsWith(".Columns.g.cs", StringComparison.Ordinal)
            )
            .Select(source => source.SourceText.ToString())
            .SelectMany(text =>
                Field()
                    .Matches(text)
                    .Select(field =>
                        $"global::Shop.Persistence.{Class().Match(text).Groups["class"].Value}.{field.Groups["name"].Value}: {field.Groups["value"].Value}"
                    )
            )
            .Order(StringComparer.Ordinal)
            .ToList();

        await Assert.That(entities.Count).IsEqualTo(7);
        await Assert.That(offered.Count).IsGreaterThan(20);
        await Assert.That(string.Join("\n", offered)).IsEqualTo(string.Join("\n", declared));
    }

    [GeneratedRegex(@"static class (?<class>\w+)")]
    private static partial Regex Class();

    [GeneratedRegex(
        @"public static readonly global::Torpor\.Sessions\.Queries\.Criteria\.(?:Text)?Column<global::[\w.]+, (?<value>.+)> (?<name>\w+) ="
    )]
    private static partial Regex Field();
}
