using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Queries;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.Flushing;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// <see cref="QueryRun"/>'s completion step (ADR-0006, Decision 12): it runs on the same statement
/// instance that executed, on the scoped and the unscoped paths, after the implicit commit, and not
/// at all when the statement or the commit fails. A failed commit is not followed by a rollback: its
/// outcome is unknown and the session discards itself.
/// </summary>
public sealed class QueryRunCompletionTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task WithoutATransactionTheStatementCompletesWithItsOwnState(bool asynchronous)
    {
        var log = new RecordingFlushTarget();

        var affected = await Run(new ScriptedDriver(), log, ExecuteOnly.Instance, asynchronous);

        await Assert.That(affected).IsEqualTo(1);
        await Assert.That(log.Calls).IsEqualTo("execute,complete:carried:1");
    }

    [Test]
    [Arguments(false, "flush-into-implicit,execute,commit-implicit,complete:carried:1")]
    [Arguments(true, "flush-into-implicit-async,execute,commit-implicit-async,complete:carried:1")]
    public async Task InTheImplicitTransactionTheStatementCompletesAfterTheCommitWithItsOwnState(
        bool asynchronous,
        string expected
    )
    {
        var log = new RecordingFlushTarget { Pending = true };

        var affected = await Run(
            new ScriptedDriver(),
            log,
            FlushWithStatement.Instance,
            asynchronous
        );

        await Assert.That(affected).IsEqualTo(1);
        await Assert.That(log.Calls).IsEqualTo(expected);
    }

    [Test]
    [Arguments(false, "flush-into-implicit,execute,rollback-implicit")]
    [Arguments(true, "flush-into-implicit-async,execute,rollback-implicit-async")]
    public async Task AFailedStatementRollsBackAndDoesNotComplete(
        bool asynchronous,
        string expected
    )
    {
        var log = new RecordingFlushTarget { Pending = true };
        var driver = new ScriptedDriver { FailsExecute = true };

        await Assert
            .That(async () => await Run(driver, log, FlushWithStatement.Instance, asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected execute failure.");

        await Assert.That(log.Calls).IsEqualTo(expected);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(false, "flush-into-implicit,execute,commit-implicit")]
    [Arguments(true, "flush-into-implicit-async,execute,commit-implicit-async")]
    public async Task AFailedCommitNeitherRollsBackNorCompletes(bool asynchronous, string expected)
    {
        var log = new RecordingFlushTarget { Pending = true, FailsCommit = true };

        await Assert
            .That(async () =>
                await Run(new ScriptedDriver(), log, FlushWithStatement.Instance, asynchronous)
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected commit failure.");

        await Assert.That(log.Calls).IsEqualTo(expected);
    }

    private static async ValueTask<int> Run(
        ScriptedDriver driver,
        RecordingFlushTarget log,
        QueryExecution execution,
        bool asynchronous
    )
    {
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var origin = new TestOrigin(connection, log, execution);
        var statement = new CarryingStatement(log);

        return asynchronous
            ? await QueryRun.RunAsync<int, CarryingStatement>(
                origin,
                connection.CreateCommand(),
                statement,
                StatementKind.Command,
                CancellationToken.None
            )
            : QueryRun.Run<int, CarryingStatement>(
                origin,
                connection.CreateCommand(),
                statement,
                StatementKind.Command
            );
    }
}
