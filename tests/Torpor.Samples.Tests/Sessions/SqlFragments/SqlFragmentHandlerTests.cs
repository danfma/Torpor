using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions.Queries;

namespace Torpor.Samples.Tests.Sessions.SqlFragments;

/// <summary>
/// A fragment is immutable and owns its memory (ADR-0042, Decision 1): <c>Of</c> consumes its
/// handler, and nothing appended afterwards reaches the fragment.
/// </summary>
public sealed class SqlFragmentHandlerTests
{
    [Test]
    public async Task AnAppendAfterOfDoesNotReachTheFragment()
    {
        var (fragment, refused) = AppendedAfterOf();
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        _ = session.CreateSQLQuery($"{fragment}").ExecuteUpdate();

        await Assert.That(scenario.Database.Commands.Single().Sql).IsEqualTo("a");
        await Assert.That(refused).IsTypeOf<InvalidOperationException>();
    }

    [Test]
    public async Task OfRefusesADefaultAndAConsumedHandler()
    {
        await Assert.That(OfADefaultHandler).Throws<ArgumentException>();
        await Assert.That(OfAConsumedHandler).Throws<ArgumentException>();
    }

    /// <summary>Appending nothing to a consumed handler is refused too.</summary>
    [Test]
    public async Task AnEmptyAppendToAConsumedHandlerThrows()
    {
        await Assert.That(AppendNoText).Throws<InvalidOperationException>();
        await Assert.That(AppendNoFragment).Throws<InvalidOperationException>();
    }

    private static void AppendNoText()
    {
        var sql = new SqlFragmentHandler(0, 0);
        _ = SqlFragment.Of(ref sql);

        sql.AppendLiteral("");
    }

    private static void AppendNoFragment()
    {
        var sql = new SqlFragmentHandler(0, 0);
        _ = SqlFragment.Of(ref sql);

        sql.AppendFormatted(SqlFragment.Empty);
    }

    private static (SqlFragment Fragment, Exception? Refused) AppendedAfterOf()
    {
        var sql = new SqlFragmentHandler(1, 1);
        sql.AppendLiteral("a");

        var copy = sql;
        var fragment = SqlFragment.Of(ref sql);

        copy.AppendLiteral("b");
        copy.AppendFormatted(1);

        try
        {
            sql.AppendLiteral("c");
        }
        catch (InvalidOperationException refused)
        {
            return (fragment, refused);
        }

        return (fragment, null);
    }

    private static void OfADefaultHandler()
    {
        var sql = default(SqlFragmentHandler);

        _ = SqlFragment.Of(ref sql);
    }

    private static void OfAConsumedHandler()
    {
        var sql = new SqlFragmentHandler(0, 0);

        _ = SqlFragment.Of(ref sql);
        _ = SqlFragment.Of(ref sql);
    }
}
