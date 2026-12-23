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
    private const string CannotFillNote =
        "'select new' cannot fill Note besides the constructor, so write criteria with a projection list, or [Sql]";

    private const string SetPriority =
        "the constructor of 'Counted' takes no argument, so write 'new Counted { Priority = ... }'";

    private const string SetBoth = "write 'new Required { Priority = ..., Note = ... }'";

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

        public sealed class Both
        {
            public Both(int priority) => Priority = priority;

            public required int Priority { get; init; }

            public string? Note { get; set; }
        }

        public sealed class Required
        {
            public Required(int priority) => Priority = priority;

            public required int Priority { get; init; }

            public required string? Note { get; init; }
        }

        public sealed class Defaulted
        {
            public Defaulted(int priority = 0) => Priority = priority;

            public int Priority { get; }

            public required string? Note { get; init; }
        }

        public sealed class DefaultedRequired
        {
            public DefaultedRequired(int priority = 0) => Priority = priority;

            public required int Priority { get; init; }

            public required string? Note { get; init; }
        }

        public sealed class Partial
        {
            public Partial(int priority = 0, long quantity = 0) => Quantity = quantity;

            public required int Priority { get; init; }

            public long Quantity { get; }

            public required string? Note { get; init; }
        }

        public sealed class Pair
        {
            public Pair(int priority, long quantity) => Priority = priority;

            public required int Priority { get; init; }
        }

        public sealed class Optional
        {
            public int Priority { get; set; }

            public string? Note { get; set; }
        }

        public sealed class Empty;

        public sealed class Partly
        {
            public required int Priority { get; init; }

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
    [Arguments("new Counted(o.Priority)", "Counted", SetPriority)]
    [Arguments("new Tagged { Note = o.Notes }", "Tagged", CannotFillNote)]
    [Arguments("new Tagged { Priority = o.Priority, Note = o.Notes }", "Tagged", CannotFillNote)]
    [Arguments("new Mixed { Priority = o.Priority, Note = o.Notes }", "Mixed", CannotFillNote)]
    [Arguments("new Mixed { Note = o.Notes }", "Mixed", CannotFillNote)]
    [Arguments("new Required(o.Priority)", "Required", SetBoth)]
    [Arguments("new Defaulted(o.Priority)", "Defaulted", CannotFillNote)]
    [Arguments(
        "new Partial(o.Priority)",
        "Partial",
        "write 'new Partial { Priority = ..., Note = ... }'"
    )]
    [Arguments(
        "new DefaultedRequired(o.Priority)",
        "DefaultedRequired",
        "write 'new DefaultedRequired { Priority = ..., Note = ... }'"
    )]
    [Arguments(
        "new Ranked { Priority = o.Priority }",
        "Ranked",
        "pass it by position in 'new Ranked(...)'"
    )]
    [Arguments(
        "new Pair { Priority = o.Priority }",
        "Pair",
        "pass what the constructor takes by position in 'new Pair(...)'"
    )]
    [Arguments(
        "new Optional(o.Priority)",
        "Optional",
        "write 'new Optional { Priority = ..., Note = ... }'"
    )]
    [Arguments("new Ranked(o.Priority, o.Notes)", "Ranked", "takes: Priority; pass only those")]
    [Arguments("new Pair(o.Priority, o.Quantity, o.Notes)", "Pair", "quantity; pass only those")]
    [Arguments("new Tagged(o.Priority, o.Notes)", "Tagged", CannotFillNote)]
    [Arguments(
        "new Both(o.Priority, o.Notes)",
        "Both",
        "write 'new Both { Priority = ..., Note = ... }'"
    )]
    [Arguments(
        "new Partly(o.Priority, o.Notes)",
        "Partly",
        "write 'new Partly { Priority = ..., Note = ... }'"
    )]
    [Arguments("new Partly(o.Priority)", "Partly", "write 'new Partly { Priority = ... }'")]
    [Arguments(
        "new Counted(o.Priority, o.Notes)",
        "Counted",
        "write 'new Counted { Priority = ... }', leaving out the values no member takes"
    )]
    [Arguments(
        "new Both(o.Priority, o.Notes, o.Quantity)",
        "Both",
        "write 'new Both { Priority = ..., Note = ... }', leaving out the values no member takes"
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

    [Test]
    [Arguments("new Counted { Priority = o.Priority }", "Counted")]
    [Arguments("new Optional { Priority = o.Priority, Note = o.Notes }", "Optional")]
    [Arguments("new Required { Priority = o.Priority, Note = o.Notes }", "Required")]
    [Arguments("new Both { Note = o.Notes, Priority = o.Priority }", "Both")]
    [Arguments(
        "new DefaultedRequired { Priority = o.Priority, Note = o.Notes }",
        "DefaultedRequired"
    )]
    [Arguments("new Partial { Priority = o.Priority, Note = o.Notes }", "Partial")]
    [Arguments("new Partly { Priority = o.Priority, Note = o.Notes }", "Partly")]
    [Arguments("new Ranked(o.Priority)", "Ranked")]
    [Arguments("new Pair(o.Priority, o.Quantity)", "Pair")]
    public async Task TheRecommendedFormOfNewCompiles(string select, string row)
    {
        var (run, output) = ContextHarness.Run(Sources(select, row));

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEmpty();
    }

    /// <summary>
    /// The initializer can fill what is missing, so no other query language is named.
    /// </summary>
    [Test]
    public async Task AMissingMemberTheInitializerCanSetIsNotSentElsewhere()
    {
        var (run, _) = ContextHarness.Run(Sources("new Both { Note = o.Notes }", "Both"));

        var message = run
            .Diagnostics.Single()
            .GetMessage(System.Globalization.CultureInfo.InvariantCulture);

        await Assert.That(message).IsEqualTo("'new Both { ... }' does not set Priority");
    }

    [Test]
    public async Task AClassWithoutMembersIsNotToldToWriteAnInitializer()
    {
        var (run, _) = ContextHarness.Run(Sources("new Empty(o.Priority)", "Empty"));

        var finding = run.Diagnostics.Single();

        await Assert.That(finding.Id).IsEqualTo("TORP0292");

        await Assert
            .That(finding.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .Contains("it has no member a column can fill");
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
        var (ids, errors, generated) = RecommendedCriteria.Compile(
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

        // Without the interceptor AliasToBean compiles too, and throws when the query runs.
        await Assert.That(generated).Contains("InterceptsLocation");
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
