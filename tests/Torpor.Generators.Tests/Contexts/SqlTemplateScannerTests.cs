using System.Linq;
using System.Threading.Tasks;
using Torpor.Generators.Contexts.Queries.Sql;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// What the scanner of a <c>[Sql]</c> text reads, and what it leaves alone (ADR-0023, Decision 6):
/// placeholders and <c>:name</c> only, never SQL.
/// </summary>
public sealed class SqlTemplateScannerTests
{
    [Test]
    [Arguments("a {Order} b :x c", "T[a ]P[Order]T[ b ]N[x]T[ c]")]
    [Arguments("{Order o}{o.Status}", "P[Order o]P[o.Status]")]
    [Arguments("{{x}} {{", "T[{x} {]")]
    [Arguments("a } b", "T[a ]S[}]T[ b]")]
    [Arguments("{Order", "U[{Order]")]
    [Arguments("{Order {x}", "U[{Order ]P[x]")]
    [Arguments(":a :b :a", "N[a]T[ ]N[b]T[ ]N[a]")]
    public async Task PlaceholdersAndParametersAreFoundInOrder(string text, string expected)
    {
        await Assert.That(Render(text)).IsEqualTo(expected);
    }

    [Test]
    [Arguments("x::text")]
    [Arguments("x := 1")]
    [Arguments("a[1:2]")]
    [Arguments("a[lo : hi]")]
    [Arguments("select $1")]
    [Arguments("a:1 b: c")]
    public async Task ACastASliceAnAssignmentAndAPositionalMarkerAreNoParameters(string text)
    {
        await Assert.That(Render(text)).IsEqualTo($"T[{text}]");
    }

    [Test]
    [Arguments("'{x} :y'")]
    [Arguments("'it''s {x} :y'")]
    [Arguments("E'it\\'s {x} :y'")]
    [Arguments("\"{x} :y\"")]
    [Arguments("\"a\"\"{x} :y\"")]
    [Arguments("-- {x} :y")]
    [Arguments("/* {x} /* :y */ {x} */")]
    [Arguments("$$ {x} :y $$")]
    [Arguments("$tag$ {x} $$ :y $tag$")]
    public async Task NothingInASkippedRegionIsRead(string region)
    {
        await Assert.That(Render($"a {region}")).IsEqualTo($"T[a {region}]");
    }

    /// <summary>A region that is never closed runs to the end, and is a part of its own so the build can say so.</summary>
    [Test]
    [Arguments("a /* {x} :y", "T[a ]R[comment]")]
    [Arguments("a 'it {x}", "T[a ]R[string]")]
    [Arguments("a \"it {x}", "T[a ]R[quoted identifier]")]
    [Arguments("a $$ {x}", "T[a ]R[dollar-quoted string]")]
    [Arguments("a $tag$ {x} $$", "T[a ]R[dollar-quoted string]")]
    public async Task ARegionThatIsNeverClosedIsReported(string text, string expected)
    {
        await Assert.That(Render(text)).IsEqualTo(expected);
    }

    /// <summary>A line comment ends at the line, so what follows is read again.</summary>
    [Test]
    public async Task ALineCommentEndsAtItsLine()
    {
        await Assert.That(Render("-- {x}\n{Order}")).IsEqualTo("T[-- {x}\n]P[Order]");
    }

    /// <summary>A <c>$</c> inside a name, or before a digit, opens no dollar-quoted string.</summary>
    [Test]
    [Arguments("a$b {Order} $c$")]
    [Arguments("$1 {Order} $2")]
    public async Task ADollarInANameOpensNoString(string text)
    {
        await Assert.That(Render(text)).Contains("P[Order]");
    }

    [Test]
    public async Task APlaceholderKnowsWhereItIs()
    {
        var parts = SqlTemplateScanner.Scan("ab{Order}cd :id");

        var placeholder = parts.OfType<SqlPlaceholder>().Single();
        var parameter = parts.OfType<SqlParameterName>().Single();

        await Assert.That(placeholder.Start).IsEqualTo(2);
        await Assert.That(placeholder.Length).IsEqualTo(7);
        await Assert.That(parameter.Start).IsEqualTo(12);
        await Assert.That(parameter.Length).IsEqualTo(3);
    }

    [Test]
    public async Task NoTextMakesTheScannerThrow()
    {
        foreach (
            var text in new[]
            {
                "",
                "{",
                "}",
                ":",
                "'",
                "\"",
                "$",
                "$$",
                "$a",
                "/*",
                "--",
                "{{",
                "}}",
                "E'\\",
            }
        )
        {
            await Assert.That(SqlTemplateScanner.Scan(text)).IsNotNull();
        }
    }

    private static string Render(string text) =>
        string.Concat(
            SqlTemplateScanner
                .Scan(text)
                .Select(part =>
                    part switch
                    {
                        SqlText sql => $"T[{sql.Value}]",
                        SqlPlaceholder placeholder => $"P[{placeholder.Body}]",
                        SqlParameterName parameter => $"N[{parameter.Name}]",
                        SqlStrayBrace => "S[}]",
                        SqlUnclosedRegion region => $"R[{region.What}]",
                        SqlUnclosedPlaceholder unclosed => $"U[{unclosed.Text}]",
                        _ => "?",
                    }
                )
        );
}
