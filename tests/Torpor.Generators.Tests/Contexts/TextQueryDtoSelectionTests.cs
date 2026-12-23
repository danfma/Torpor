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

    [Test]
    [Arguments("new Counted(o.Priority)", "Counted", "write 'new Counted { Member = ... }'")]
    [Arguments(
        "new Tagged { Note = o.Notes }",
        "Tagged",
        "pass what the constructor takes by position in 'new Tagged(...)'"
    )]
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
