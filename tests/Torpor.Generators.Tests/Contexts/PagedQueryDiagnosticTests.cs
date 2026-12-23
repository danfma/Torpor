using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>Where a <c>Page</c> parameter is refused at build time (ADR-0023, Amendment 5).</summary>
public sealed class PagedQueryDiagnosticTests
{
    private const string Page = "Torpor.Sessions.Queries.Page";

    private const string Query = """[Query("from o in Orders select o")] """;

    private const string NotCounted =
        "parameter 'page' is a Page, which a count or exists query does not apply; remove it";

    private const string OneEntity =
        "parameter 'page' is a Page, and a query that returns one entity has no page; remove it, or return ValueTask<IList<Order>>";

    [Test]
    [Arguments("", "long", NotCounted)]
    [Arguments("", "bool", NotCounted)]
    [Arguments("", "Order?", OneEntity)]
    [Arguments("", "Order", OneEntity)]
    [Arguments(Query, "long", NotCounted)]
    [Arguments(Query, "bool", NotCounted)]
    [Arguments(Query, "Order?", OneEntity)]
    [Arguments(Query, "Order", OneEntity)]
    public async Task APageNeedsAListOfEntities(string attribute, string result, string reason)
    {
        await AssertRefused(
            $"{attribute}public partial ValueTask<{result}> Find({Page} page);",
            reason
        );
    }

    [Test]
    [Arguments("")]
    [Arguments(Query)]
    public async Task ASecondPageIsRefused(string attribute)
    {
        await AssertRefused(
            $"{attribute}public partial ValueTask<IList<Order>> Find({Page} first, {Page} second);",
            "it has more than one Page parameter"
        );
    }

    [Test]
    [Arguments("")]
    [Arguments(Query)]
    public async Task ANullablePageIsRefused(string attribute)
    {
        await AssertRefused(
            $"{attribute}public partial ValueTask<IList<Order>> Find({Page}? page);",
            "parameter 'page' is a nullable Page, and a query applies the page it is given; declare it without '?', or declare a second method without it"
        );
    }

    /// <summary>The default of a page is no page, so a call that omits it could only throw.</summary>
    [Test]
    [Arguments("", "Page page = default")]
    [Arguments(Query, "Page page = default")]
    [Arguments("", "Page page = new()")]
    [Arguments(Query, "Page page = default(Page)")]
    [Arguments("", "[System.Runtime.InteropServices.Optional] Page page")]
    public async Task AnOptionalPageIsRefused(string attribute, string parameter)
    {
        await AssertRefused(
            $"{attribute}public partial ValueTask<IList<Order>> Find({parameter.Replace("Page page", Page + " page").Replace("(Page)", $"({Page})")});",
            "parameter 'page' is an optional Page, and the default value of a Page is no page, so a call that omits it throws; remove the default, or declare a second method without it"
        );
    }

    /// <summary><c>[Sql]</c> writes its own paging, and the message says how.</summary>
    [Test]
    [Arguments("ValueTask<IList<Order>>")]
    [Arguments("ValueTask<long>")]
    public async Task ASqlQueryDoesNotApplyAPage(string result)
    {
        await AssertRefused(
            $$"""[Sql("SELECT {o.*} FROM {Order o}")] public partial {{result}} Find({{Page}} page);""",
            "parameter 'page' is a Page, which [Sql] does not apply; write LIMIT :take OFFSET :skip in its text and take the two numbers as int parameters"
        );
    }

    /// <summary>The text that reads the page as a value is one mistake, and one error.</summary>
    [Test]
    public async Task ASqlTextThatNamesThePageIsReportedOnce()
    {
        var diagnostic = Refusal(
            $$"""[Sql("SELECT {o.*} FROM {Order o} LIMIT :page")] public partial ValueTask<IList<Order>> Find({{Page}} page);"""
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0077");
    }

    /// <summary>An association is refused on <c>[Sql]</c>, and its name in the text is that one mistake.</summary>
    [Test]
    public async Task ASqlTextThatNamesAnAssociationIsReportedOnce()
    {
        var diagnostic = Refusal(
            """[Sql("SELECT {o.*} FROM {Order o} WHERE :lines IS NULL")] public partial ValueTask<IList<Order>> Find(Torpor.Sessions.Associations.Association<Order> lines);"""
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0077");
    }

    /// <summary>Paging written as text, as LINQ or SQL would write it, is told of the parameter.</summary>
    [Test]
    [Arguments("from o in Orders select o take 5")]
    [Arguments("from o in Orders select o skip 5")]
    [Arguments("from o in Orders select o limit 5")]
    [Arguments("(from o in Orders select o).Take(5)")]
    [Arguments("(from o in Orders select o).Skip(5)")]
    public async Task PagingWrittenInAQueryTextNamesThePageParameter(string query)
    {
        var diagnostic = Refusal(
            $"""[Query("{query}")] public partial ValueTask<IList<Order>> Find();"""
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0089");
        await Assert.That(diagnostic.Message).Contains("a Page parameter");
    }

    [Test]
    public async Task APageIsNoValueOfAQueryText()
    {
        var diagnostic = Refusal(
            $"""[Query("from o in Orders where o.Priority == page select o")] public partial ValueTask<IList<Order>> Find({Page} page);"""
        );

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0081");

        await Assert
            .That(diagnostic.Message)
            .Contains("it controls the query and is not a value the query compares");
    }

    private static async Task AssertRefused(string members, string reason)
    {
        var diagnostic = Refusal(members);

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0077");
        await Assert.That(diagnostic.Message).Contains(": " + reason + ";");
    }

    private static (string Id, string Message) Refusal(string members)
    {
        var diagnostic = ContextHarness
            .Reported(ContextSources.TradingSession, ContextSources.OrderRepositoryPart(members))
            .Single(found => found.Id.StartsWith("TORP", StringComparison.Ordinal));

        return (diagnostic.Id, diagnostic.GetMessage(CultureInfo.InvariantCulture));
    }
}
