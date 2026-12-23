using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// The class a <c>select new</c> creates (ADR-0041, Decision 6): what reading it as a DTO finds is
/// reported through <c>[Query]</c>, and its name is matched however it is spaced.
/// </summary>
public sealed class TextQueryDtoSelectionTests
{
    private const string Dtos = """
        #nullable enable
        namespace Shop;

        public abstract record Vague(int Priority);

        public sealed class TwoWays
        {
            public TwoWays(int priority) { }

            public TwoWays(long quantity) { }
        }

        public sealed record Ranked(int Priority);

        public sealed class Counted
        {
            public required int Priority { get; init; }
        }

        public sealed record Tagged(int Priority)
        {
            public string? Note { get; set; }
        }

        public sealed record Mixed(int Priority)
        {
            public required string? Note { get; init; }
        }

        #nullable disable
        public sealed class Loose
        {
            public string Notes { get; set; }
        }
        """;

    // The DTO ids are below those of the context API, so the run's own diagnostics are read.
    [Test]
    [Arguments("new Vague(o.Priority)", "Vague", "TORP0049")]
    [Arguments("new TwoWays(o.Priority)", "TwoWays", "TORP0052")]
    public async Task ADtoThatCannotBeReadIsReportedAndNotImplemented(
        string select,
        string row,
        string id
    )
    {
        var (source, ids) = Generated(select, row);

        await Assert.That(ids).IsEqualTo(id);
        await Assert.That(source).DoesNotContain("SetProjection");
    }

    [Test]
    public async Task ADtoWarningIsReportedBesideTheImplementation()
    {
        var (source, ids) = Generated("new Loose { Notes = o.Notes }", "Loose");

        await Assert.That(ids).IsEqualTo("TORP0054");
        await Assert.That(source).Contains("SetProjection");
    }

    [Test]
    [Arguments("new Shop . Ranked(o.Priority)")]
    [Arguments("new Shop\\n.Ranked(o.Priority)")]
    [Arguments("new global :: Shop.Ranked(o.Priority)")]
    [Arguments("new @Ranked(o.Priority)")]
    public async Task AQualifiedNameIsTheSameNameHoweverItIsSpaced(string select)
    {
        var (source, ids) = Generated(select, "Ranked");

        await Assert.That(ids).IsEmpty();
        await Assert.That(source).Contains("SetProjection");
    }

    private const string CannotFillNote =
        "'select new' cannot fill Note besides the constructor, so write criteria with a projection list, or [Sql]";

    private const string SetPriority =
        "the constructor of 'Counted' takes no argument, so write 'new Counted { Priority = ... }'";

    [Test]
    [Arguments("new Counted(o.Priority)", "Counted", SetPriority)]
    [Arguments("new Tagged { Note = o.Notes }", "Tagged", CannotFillNote)]
    [Arguments("new Tagged { Priority = o.Priority, Note = o.Notes }", "Tagged", CannotFillNote)]
    [Arguments("new Mixed { Priority = o.Priority, Note = o.Notes }", "Mixed", CannotFillNote)]
    [Arguments("new Mixed { Note = o.Notes }", "Mixed", CannotFillNote)]
    public async Task ARefusedFormOfNewNamesTheFormThatWorks(
        string select,
        string row,
        string remedy
    )
    {
        var (run, _) = ContextHarness.Run(Sources(select, row));
        var finding = run.Diagnostics.Single();

        await Assert.That(finding.Id).IsEqualTo("TORP0292");

        await Assert
            .That(finding.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .Contains(remedy);
    }

    [Test]
    public async Task TheInitializerNamedForAParameterlessClassCompiles()
    {
        var (run, output) = ContextHarness.Run(
            Sources("new Counted { Priority = o.Priority }", "Counted")
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEmpty();
    }

    [Test]
    [Arguments("Tagged")]
    [Arguments("Mixed")]
    public async Task SqlNamedForAMemberBesideTheConstructorCompiles(string row)
    {
        var (run, output) = ContextHarness.Run(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                $"[Sql(\"SELECT priority, notes AS note FROM orders\")] public partial ValueTask<IList<{row}>> Find();"
            ),
            Dtos
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEmpty();
    }

    [Test]
    [Arguments("Tagged")]
    [Arguments("Mixed")]
    public async Task AProjectionListNamedForAMemberBesideTheConstructorCompiles(string row)
    {
        var (ids, errors) = RecommendedCriteria.Compile(
            Dtos,
            $$"""
            using Shop;
            using Shop.Persistence;
            using Torpor.Sessions;
            using Torpor.Sessions.Queries;
            using Torpor.Sessions.Queries.Criteria;

            internal static class Recommended
            {
                public static object Rows(ISession session) =>
                    session
                        .Query<Order>()
                        .SetProjection(
                            Projections
                                .ProjectionList<Order>()
                                .Add(Projections.Property(OrderColumns.Priority), "Priority")
                                .Add(Projections.Property(OrderColumns.Notes), "Note")
                        )
                        .SetResultTransformer(Transformers.AliasToBean<{{row}}>())
                        .List();
            }
            """
        );

        await Assert.That(ids).IsEmpty();
        await Assert.That(errors).IsEmpty();
    }

    private static string[] Sources(string select, string row) =>
        [
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                $"[Query(\"from o in Orders select {select}\")] public partial ValueTask<IList<{row}>> Find();"
            ),
            Dtos,
        ];

    private static (string Source, string Ids) Generated(string select, string row)
    {
        var (run, _) = ContextHarness.Run(Sources(select, row));

        return (
            ContextHarness.ContextSourceOf(run, "TradingSession"),
            string.Join(",", run.Diagnostics.Select(diagnostic => diagnostic.Id))
        );
    }
}
