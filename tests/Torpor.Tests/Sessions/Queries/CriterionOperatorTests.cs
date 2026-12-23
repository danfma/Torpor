using System;
using System.Threading.Tasks;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// <c>&amp;</c>, <c>|</c>, <c>!</c>, <c>&amp;&amp;</c> and <c>||</c> build the same predicate as
/// <see cref="Restrictions"/>: the same SQL, the same parameters in the same order (ADR-0038,
/// Decision 2).
/// </summary>
public sealed class CriterionOperatorTests
{
    private const string Select = "SELECT \"id\", \"name\" FROM \"widgets\" WHERE ";

    private static readonly EntityShape Shape = EntityShape.Create(
        TableName.From("widgets"),
        ["id", "name"],
        ["id"]
    );

    private static readonly Column<object, int> Id = Column<object, int>.Generated(
        Shape,
        0,
        "C0",
        static (value, sink) => sink.Add(value),
        static (reader, ordinal) => reader.GetInt32(ordinal)
    );

    private static readonly TextColumn<object, string> Name = TextColumn<object, string>.Generated(
        Shape,
        1,
        "C1",
        static (value, sink) => sink.Add(value),
        static (reader, ordinal) => reader.GetString(ordinal)
    );

    private static readonly Criterion<object> A = Id.Eq(1);
    private static readonly Criterion<object> B = Id.Gt(2);
    private static readonly Criterion<object> C = Name.Eq("c");

    [Test]
    [Arguments("and", "\"id\" = $1 AND \"id\" > $2")]
    [Arguments("short-circuit-and", "\"id\" = $1 AND \"id\" > $2")]
    [Arguments("or", "\"id\" = $1 OR \"id\" > $2")]
    [Arguments("short-circuit-or", "\"id\" = $1 OR \"id\" > $2")]
    [Arguments("not", "NOT (\"id\" = $1)")]
    [Arguments("double-not", "NOT (NOT (\"id\" = $1))")]
    [Arguments("or-of-and", "\"id\" = $1 OR \"id\" > $2 AND \"name\" = $3")]
    [Arguments("and-of-or", "\"id\" = $1 AND (\"id\" > $2 OR \"name\" = $3)")]
    [Arguments("or-before-and", "(\"id\" = $1 OR \"id\" > $2) AND \"name\" = $3")]
    [Arguments("not-of-group", "NOT (\"id\" = $1 AND \"id\" > $2)")]
    [Arguments("negated-inside-group", "\"id\" = $1 AND (\"id\" > $2 OR NOT (\"name\" = $3))")]
    [Arguments("chain", "\"id\" = $1 AND \"id\" > $2 AND \"name\" = $3")]
    public async Task OperatorsRenderAndBindAsRestrictionsDo(string expression, string predicate)
    {
        var (operators, restrictions) = expression switch
        {
            "and" => (A & B, Restrictions.And(A, B)),
            "short-circuit-and" => (A && B, Restrictions.And(A, B)),
            "or" => (A | B, Restrictions.Or(A, B)),
            "short-circuit-or" => (A || B, Restrictions.Or(A, B)),
            "not" => (!A, Restrictions.Not(A)),
            "double-not" => (!!A, Restrictions.Not(Restrictions.Not(A))),
            "or-of-and" => (A || B && C, Restrictions.Or(A, Restrictions.And(B, C))),
            "and-of-or" => (A && (B || C), Restrictions.And(A, Restrictions.Or(B, C))),
            "or-before-and" => ((A || B) && C, Restrictions.And(Restrictions.Or(A, B), C)),
            "not-of-group" => (!(A && B), Restrictions.Not(Restrictions.And(A, B))),
            "negated-inside-group" => (
                A && (B || !C),
                Restrictions.And(A, Restrictions.Or(B, Restrictions.Not(C)))
            ),
            _ => (A && B && C, Restrictions.And(Restrictions.And(A, B), C)),
        };

        var actual = Rendered(operators);

        await Assert.That(actual.Sql).IsEqualTo(Select + predicate);
        await Assert.That(actual).IsEqualTo(Rendered(restrictions));
    }

    [Test]
    public async Task TrueAndFalseAreBothFalseSoBothSidesAreEvaluated()
    {
        var entered = false;

        if (A)
        {
            entered = true;
        }

        var evaluated = 0;

        Criterion<object> Term()
        {
            evaluated++;

            return B;
        }

        _ = A && Term();
        _ = A || Term();

        await Assert.That(entered).IsFalse();
        await Assert.That(evaluated).IsEqualTo(2);
    }

    [Test]
    [Arguments("and-left")]
    [Arguments("and-right")]
    [Arguments("or-left")]
    [Arguments("or-right")]
    [Arguments("short-circuit-and-left")]
    [Arguments("short-circuit-and-right")]
    [Arguments("short-circuit-or-left")]
    [Arguments("short-circuit-or-right")]
    [Arguments("not")]
    public async Task ANullOperandThrowsWhatRestrictionsThrows(string expression)
    {
        var missing = (Criterion<object>)null!;
        var compose = Composing(expression, missing);

        var expected = Assert.Throws<ArgumentNullException>(() => Restrictions.And(A, missing));

        var actual = Assert.Throws<ArgumentNullException>(() => compose());

        await Assert.That(actual.ParamName).IsEqualTo(expected.ParamName);
    }

    private static Func<Criterion<object>> Composing(
        string expression,
        Criterion<object> missing
    ) =>
        expression switch
        {
            "and-left" => () => missing & A,
            "and-right" => () => A & missing,
            "or-left" => () => missing | A,
            "or-right" => () => A | missing,
            "short-circuit-and-left" => () => missing && A,
            "short-circuit-and-right" => () => A && missing,
            "short-circuit-or-left" => () => missing || A,
            "short-circuit-or-right" => () => A || missing,
            _ => () => !missing,
        };

    private static (string Sql, string Parameters) Rendered(Criterion<object> criterion)
    {
        var query = new CriteriaDefinition<object>(new CriteriaSource(Shape)).Where(criterion);
        var binder = new Conversion.Fakes.RecordingBinder();

        query.BindForTest(binder.Sink(), query.Select);

        return (query.RenderSelect(), string.Join(",", binder.Calls));
    }
}
