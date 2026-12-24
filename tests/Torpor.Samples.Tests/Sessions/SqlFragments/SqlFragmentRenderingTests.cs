using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Persistence.Orders;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Appointments;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions.SqlFragments;

/// <summary>
/// The text a fragment writes into a native query (ADR-0042, Decisions 1, 3 and 5), over the fake
/// database: every cell of the table of the helpers, parentheses, numbering and comments.
/// </summary>
public sealed class SqlFragmentRenderingTests
{
    private static readonly SqlFragment A = SqlFragment.Of($"a");

    private static readonly SqlFragment B = SqlFragment.Of($"b");

    private static readonly SqlFragment None = SqlFragment.Empty;

    [Test]
    public async Task AndWritesNothingForNoPartAndParenthesesForTheOthers()
    {
        await Assert.That(Rendered(SqlFragment.And())).IsEqualTo("");
        await Assert.That(Rendered(SqlFragment.And(None, None))).IsEqualTo("");
        await Assert.That(Rendered(SqlFragment.And(None, A))).IsEqualTo("(a)");
        await Assert.That(Rendered(SqlFragment.And(A, None, B))).IsEqualTo("((a) AND (b))");
    }

    [Test]
    public async Task OrWritesNothingForEmptyPartsAndParenthesesForTheOthers()
    {
        await Assert.That(Rendered(SqlFragment.Or(None, None))).IsEqualTo("");
        await Assert.That(Rendered(SqlFragment.Or(None, A))).IsEqualTo("(a)");
        await Assert.That(Rendered(SqlFragment.Or(A, None, B))).IsEqualTo("((a) OR (b))");
    }

    [Test]
    public async Task OrOfNoArgumentThrows()
    {
        await Assert.That(() => SqlFragment.Or()).Throws<ArgumentException>();
        await Assert.That(() => SqlFragment.Or([])).Throws<ArgumentException>();
    }

    [Test]
    public async Task WhereWritesTheKeywordOnlyWhenAConditionIsLeft()
    {
        await Assert.That(Rendered(SqlFragment.Where())).IsEqualTo("");
        await Assert.That(Rendered(SqlFragment.Where(None, None))).IsEqualTo("");
        await Assert.That(Rendered(SqlFragment.Where(None, A))).IsEqualTo("WHERE (a)");
        await Assert.That(Rendered(SqlFragment.Where(A, None, B))).IsEqualTo("WHERE (a) AND (b)");
    }

    [Test]
    public async Task TheResultOfAndOrOrIsNotWrappedAgain()
    {
        var either = SqlFragment.Or(A, B);

        await Assert.That(Rendered(SqlFragment.And(either, A))).IsEqualTo("(((a) OR (b)) AND (a))");

        await Assert.That(Rendered(SqlFragment.And(either))).IsEqualTo("((a) OR (b))");
        await Assert.That(Rendered(SqlFragment.Or(SqlFragment.And(A)))).IsEqualTo("(a)");

        await Assert
            .That(Rendered(SqlFragment.Where(SqlFragment.And(A, B))))
            .IsEqualTo("WHERE ((a) AND (b))");
    }

    [Test]
    public async Task AFragmentThatSplicesAGroupIsWrappedAgain()
    {
        var joined = SqlFragment.Of($"{SqlFragment.Or(A, B)} AND c");

        await Assert.That(Rendered(SqlFragment.And(joined))).IsEqualTo("(((a) OR (b)) AND c)");
    }

    [Test]
    public async Task HolesAreNumberedAcrossTheStatementInOrder()
    {
        var first = 1;
        var inside = 2;
        var nested = 3;
        var last = 4;

        var filter = SqlFragment.Of($"y = {inside} AND {SqlFragment.Of($"z = {nested}")}");

        var command = Run(session =>
            session.CreateSQLQuery($"x = {first} AND {filter} AND w = {last}")
        );

        await Assert.That(command.Sql).IsEqualTo("x = $1 AND y = $2 AND z = $3 AND w = $4");

        await Assert.That(command.ParameterText).IsEqualTo("Int32:1 | Int32:2 | Int32:3 | Int32:4");
    }

    [Test]
    public async Task OneFragmentSplicedTwiceBindsItsValuesTwice()
    {
        var value = 7;
        var filter = SqlFragment.Of($"x = {value}");

        var command = Run(session => session.CreateSQLQuery($"{filter} OR {filter}"));

        await Assert.That(command.Sql).IsEqualTo("x = $1 OR x = $2");
        await Assert.That(command.ParameterText).IsEqualTo("Int32:7 | Int32:7");
    }

    [Test]
    public async Task ANamedPlaceholderStyleNumbersTheHolesOfAFragment()
    {
        var scenario = new SessionScenario(binder: new NamedFakeBinder());
        await using var session = scenario.Factory.OpenSession();
        var value = 7;
        var filter = SqlFragment.Of($"x = {value}");

        _ = session.CreateSQLQuery($"{value} AND {filter}").ExecuteUpdate();

        await Assert.That(scenario.Database.Commands.Single().Sql).IsEqualTo("@p0 AND x = @p1");
    }

    [Test]
    public async Task AMappedNameIsAHoleOfAFragmentToo()
    {
        var value = 1;
        var filter = SqlFragment.Of($"{OrderColumns.Version.Of("o")} > {value}");

        var command = Run(session =>
            session.CreateSQLQuery($"SELECT 1 FROM {OrderColumns.Table} o WHERE {filter}")
        );

        await Assert
            .That(command.Sql)
            .IsEqualTo("SELECT 1 FROM \"orders\" o WHERE o.\"version\" > $1");
    }

    [Test]
    public async Task ATextWithACommentEndsWithALineBreak()
    {
        var value = 1;

        await Assert.That(Rendered(SqlFragment.Of($"a -- why"))).IsEqualTo("a -- why\n");

        var command = Run(session =>
            session.CreateSQLQuery($"{SqlFragment.Where(SqlFragment.Of($"a = {value} -- why"), B)}")
        );

        await Assert.That(command.Sql).IsEqualTo("WHERE (a = $1 -- why\n) AND (b)");
    }

    [Test]
    public async Task ACommentFormedByTwoTextsEndsWithALineBreak()
    {
        await Assert.That(Rendered(SqlFragment.Of($"a -" + $"- why"))).IsEqualTo("a -- why\n");

        await Assert
            .That(Rendered(SqlFragment.Of($"a -{SqlFragment.Empty}- why")))
            .IsEqualTo("a -- why\n");

        await Assert
            .That(Rendered(SqlFragment.Of($"a -{SqlFragment.Of($"-1")}")))
            .IsEqualTo("a --1\n");

        await Assert.That(Rendered(SqlFragment.Of($"a -{None}b"))).IsEqualTo("a -b");
    }

    [Test]
    public async Task ATextInterpolatedInsideAHoleStaysOneParameter()
    {
        var term = "x";

        var direct = Run(session => session.CreateSQLQuery($"name LIKE {$"%{term}%"}"));

        var spliced = Run(session =>
            session.CreateSQLQuery($"{SqlFragment.Of($"name LIKE {$"%{term}%"}")}")
        );

        await Assert.That(direct.Sql).IsEqualTo("name LIKE $1");
        await Assert.That(spliced.Sql).IsEqualTo("name LIKE $1");
        await Assert.That(spliced.ParameterText).IsEqualTo("String:%x%");
    }

    [Test]
    public async Task AFragmentReadsItsArraysWhenItIsSpliced()
    {
        var scenario = new SessionScenario(register: AppointmentMappings.AddTo);
        await using var session = scenario.Factory.OpenSession();
        var moods = new[] { Mood.Happy };
        var filter = SqlFragment.Of($"x = ANY({moods})");

        moods[0] = Mood.Sad;

        _ = session.CreateSQLQuery($"{filter}").ExecuteUpdate();

        await Assert.That(scenario.Database.Commands.Single().ParameterText).Contains("Sad");
    }

    private static string Rendered(SqlFragment fragment) =>
        Run(session => session.CreateSQLQuery($"{fragment}")).Sql;

    private static Fakes.ExecutedCommand Run(Func<ISession, ISQLQuery> query)
    {
        var scenario = new SessionScenario();
        using var session = scenario.Factory.OpenSession();

        _ = query(session).ExecuteUpdate();

        return scenario.Database.Commands.Single();
    }
}
