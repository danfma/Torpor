using System.Threading.Tasks;
using Torpor.Sql.Schema;

namespace Torpor.Tests.Sql.Schema;

/// <summary>
/// The literals of a check constraint as PostgreSQL writes it back (ADR-0029, Decision 5): the
/// definitions are the ones <c>pg_get_constraintdef</c> gives for ADR-0021's enum DDL.
/// </summary>
public sealed class PostgreSqlCheckLiteralsTests
{
    [Test]
    public async Task TheLabelsOfATextColumnAreItsStringLiterals()
    {
        var (texts, integers) = PostgreSqlCheckLiterals.Read(
            "CHECK ((status = ANY (ARRAY['draft'::text, 'it''s paid'::text])))"
        );

        await Assert.That(string.Join("|", texts)).IsEqualTo("draft|it's paid");
        await Assert.That(integers).IsEmpty();
    }

    [Test]
    public async Task TheLabelsOfAVarcharColumnIgnoreTheCasts()
    {
        var (texts, _) = PostgreSqlCheckLiterals.Read(
            "CHECK (((status)::text = ANY ((ARRAY['a'::character varying, 'b'::character varying])::text[])))"
        );

        await Assert.That(string.Join("|", texts)).IsEqualTo("a|b");
    }

    [Test]
    public async Task TheValuesOfAnIntegerColumnAreItsNumbersQuotedNegativesIncluded()
    {
        var (texts, integers) = PostgreSqlCheckLiterals.Read(
            "CHECK ((\"rank2\" = ANY (ARRAY['-1'::integer, 0, 2, '3000000000'::bigint])))"
        );

        await Assert.That(texts).IsEmpty();
        await Assert.That(string.Join("|", integers)).IsEqualTo("-1|0|2|3000000000");
    }

    [Test]
    public async Task ANumericLabelOfATextColumnStaysText()
    {
        var (texts, integers) = PostgreSqlCheckLiterals.Read(
            "CHECK ((code = ANY (ARRAY['1'::text, '2'::text])))"
        );

        await Assert.That(string.Join("|", texts)).IsEqualTo("1|2");
        await Assert.That(integers).IsEmpty();
    }

    [Test]
    public async Task IdentifiersWithDigitsAndDecimalsAreNotValues()
    {
        var (_, integers) = PostgreSqlCheckLiterals.Read(
            "CHECK (((level_2 > 1.5) AND (\"x 9\" = ANY (ARRAY[-4, 7]))))"
        );

        await Assert.That(string.Join("|", integers)).IsEqualTo("-4|7");
    }
}
