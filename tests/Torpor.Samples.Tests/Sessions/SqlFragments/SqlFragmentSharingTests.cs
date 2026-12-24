using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions.Queries;

namespace Torpor.Samples.Tests.Sessions.SqlFragments;

/// <summary>A fragment holds no session (ADR-0042, Decision 2), so it is shared and outlives an await.</summary>
public sealed class SqlFragmentSharingTests
{
    private static readonly SqlFragment Shared = SqlFragment.Where(SqlFragment.Of($"x = {7}"));

    [Test]
    public async Task OneFragmentServesParallelSessions()
    {
        var statements = await Task.WhenAll(
            Enumerable.Range(0, 64).Select(_ => Task.Run(RunAsync))
        );

        await Assert.That(statements.Distinct().Single()).IsEqualTo("WHERE (x = $1) / Int32:7");
    }

    [Test]
    public async Task AFragmentLivesPastAnAwait()
    {
        var value = 1;
        var filter = SqlFragment.Of($"x = {value}");

        await Task.Yield();

        var statement = SqlFragment.Where(filter);

        await Assert.That(statement.IsEmpty).IsFalse();
        await Assert.That(await RunAsync(statement)).IsEqualTo("WHERE (x = $1) / Int32:1");
    }

    private static Task<string> RunAsync() => RunAsync(Shared);

    private static async Task<string> RunAsync(SqlFragment fragment)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        _ = await session.CreateSQLQuery($"{fragment}").ExecuteUpdateAsync();

        var command = scenario.Database.Commands.Single();

        return $"{command.Sql} / {command.ParameterText}";
    }
}
