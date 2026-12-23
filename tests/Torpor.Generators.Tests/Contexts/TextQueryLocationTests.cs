using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// Each diagnostic of a <c>[Query]</c> text lands on its token, however the text is written
/// (ADR-0023, Decision 8, "Error locations").
/// </summary>
public sealed class TextQueryLocationTests
{
    private const string Rows = "public partial ValueTask<IList<Order>> Find";

    private static readonly (string Id, string Query, string Token, string Declaration)[] Cases =
    [
        (
            "TORP0089",
            "from o in Orders where o.Priority == p AND o.Priority == p select o",
            "AND",
            $"{Rows}(int p);"
        ),
        ("TORP0089", "from o in Orders select o ;", ";", $"{Rows}();"),
        ("TORP0090", "from o in Order select o", "Order", $"{Rows}();"),
        (
            "TORP0091",
            "from o in Orders where o.Priority == minimum select o",
            "minimum",
            $"{Rows}();"
        ),
        (
            "TORP0092",
            "from o in Orders join c in Customers on o.CustomerId equals c.Id select o",
            "join",
            $"{Rows}();"
        ),
        (
            "TORP0092",
            "from o in Orders where o.Status > s select o",
            "o.Status > s",
            $"{Rows}(OrderStatus s);"
        ),
        (
            "TORP0085",
            "from o in Orders where o.TotalAmount == p select o",
            "o.TotalAmount",
            $"{Rows}(decimal p);"
        ),
        (
            "TORP0082",
            "from o in Orders where o.Total == p select o",
            "o.Total",
            $"{Rows}(decimal p);"
        ),
        (
            "TORP0079",
            "from c in Customers select c",
            "Customers",
            "public partial ValueTask<long> Find();"
        ),
        (
            "TORP0230",
            "from o in Orders where o.CustomerId != c select o",
            "o.CustomerId != c",
            $"{Rows}(System.Guid c);"
        ),
    ];

    public static IEnumerable<Func<(int, string)>> EveryCaseInEveryForm() =>
        from index in Enumerable.Range(0, Cases.Length)
        from form in TextQueryLocations.Forms
        select new Func<(int, string)>(() => (index, form));

    [Test]
    [MethodDataSource(nameof(EveryCaseInEveryForm))]
    public async Task ADiagnosticIsOnItsTokenInEveryFormOfTheLiteral(int index, string form)
    {
        var (id, query, token, declaration) = Cases[index];

        var members = TextQueryLocations.Method(
            TextQueryLocations.Argument(form, query),
            declaration
        );

        var diagnostic = TextQueryLocations.Reported(members).Single();

        await Assert.That(diagnostic.Id).IsEqualTo(id);

        await Assert
            .That(TextQueryLocations.TextAt(diagnostic, members))
            .IsEqualTo(TextQueryLocations.Written(form, token));
    }

    [Test]
    public async Task ATextThatIsAConstantIsLocatedOnTheArgument()
    {
        const string members = """
            private const string Text = "from o in Order select o";

            [Query(Text)]
            public partial ValueTask<IList<Order>> Find();
            """;

        var diagnostic = TextQueryLocations.Reported(members).Single();

        await Assert.That(TextQueryLocations.TextAt(diagnostic, members)).IsEqualTo("Text");
    }

    [Test]
    [Arguments("")]
    [Arguments("from")]
    [Arguments("where o.Priority == 1 select o")]
    [Arguments("o.Priority == p")]
    public async Task ATextThatIsNoQueryIsTorp0089OnTheWholeArgumentAndSaysWhatToWrite(string text)
    {
        var members = $"[Query(\"{text}\")] {Rows}();";

        var diagnostic = TextQueryLocations.Reported(members).Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0089");

        await Assert
            .That(TextQueryLocations.MessageOf(diagnostic))
            .IsEqualTo(
                "Query: the text is not a query expression; write 'from o in Orders where … select o'"
            );

        await Assert.That(TextQueryLocations.TextAt(diagnostic, members)).IsEqualTo($"\"{text}\"");
    }
}
