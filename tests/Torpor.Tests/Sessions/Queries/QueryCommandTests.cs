using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Transactions;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// The native-statement I/O boundary of <see cref="QueryCommand"/> (ADR-0006, Decision 10): which
/// failures apply the statement's reaction, which exception propagates when closing the reader
/// fails, and that the command is disposed whatever happens. A recording reaction stands for any
/// reaction; the rollback-only one is checked through <c>ExecuteNonQuery</c>, the path no public API
/// reaches yet.
/// </summary>
public sealed class QueryCommandTests
{
    private const string RollbackOnly =
        "The transaction is rollback-only because a database call inside it failed; roll it back or dispose it.";

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailedExecuteNonQueryMakesTheUsersTransactionRollbackOnly(bool asynchronous)
    {
        var driver = new ScriptedDriver { FailsExecute = true };
        using var connection = new SessionConnection(new ScriptedDataSource(driver));
        var transaction = new SessionTransaction(
            new DetachingOwner(connection),
            connection.BeginTransaction()
        );
        var command = new QueryCommand(connection, connection.CreateCommand(), transaction);

        await Assert
            .That(async () => await ExecuteNonQuery(command, asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected execute failure.");

        await Assert
            .That(transaction.Commit)
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACommandCreatedBeforeTheTransactionBeganJoinsItWhenItExecutes(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver();
        using var connection = new SessionConnection(new ScriptedDataSource(driver));
        var created = connection.CreateCommand();
        var transaction = new SessionTransaction(
            new DetachingOwner(connection),
            connection.BeginTransaction()
        );

        var affected = await ExecuteNonQuery(
            new QueryCommand(connection, created, transaction),
            asynchronous
        );

        transaction.Commit();

        await Assert.That(affected).IsEqualTo(1);
        await Assert.That(driver.Events).IsEqualTo("open,begin,execute-in-transaction");
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailedOpenDisposesTheCommandWithoutReacting(bool asynchronous)
    {
        var driver = new ScriptedDriver { FailsOpen = true };
        var log = new ReactionLog();
        using var connection = new SessionConnection(new ScriptedDataSource(driver));
        var command = new QueryCommand(connection, connection.CreateCommand(), null);

        await Assert
            .That(async () => await Read(command, new CountingMaterializer(log), log, asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected open failure.");

        await Assert.That(log.Reactions).IsEqualTo(0);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailedExecutionReacts(bool asynchronous)
    {
        var driver = new ScriptedDriver { FailsExecute = true };
        var log = new ReactionLog();
        var command = NewCommand(driver);

        await Assert
            .That(async () => await Read(command, new CountingMaterializer(log), log, asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected execute failure.");

        await Assert.That(log.Reactions).IsEqualTo(1);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailedReadReactsAgainstTheLiveState(bool asynchronous)
    {
        var driver = new ScriptedDriver { Rows = 3, FailsReadAt = 1 };
        var log = new ReactionLog();
        var command = NewCommand(driver);

        await Assert
            .That(async () => await Read(command, new CountingMaterializer(log), log, asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected read failure.");

        // The reaction sees the row taken after the command started, not a snapshot of its start.
        await Assert.That(log.Reactions).IsEqualTo(1);
        await Assert.That(log.RowsTakenAtLastReaction).IsEqualTo(1);
        await Assert.That(driver.Events).IsEqualTo("open,execute,read,close");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACloseFailureAfterAFailedReadKeepsTheReadFailureAndReactsToBoth(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver
        {
            Rows = 1,
            FailsReadAt = 0,
            FailsClose = true,
        };
        var log = new ReactionLog();
        var command = NewCommand(driver);

        await Assert
            .That(async () => await Read(command, new CountingMaterializer(log), log, asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected read failure.");

        await Assert.That(log.Reactions).IsEqualTo(2);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AMaterializerFailureDoesNotReact(bool asynchronous)
    {
        var driver = new ScriptedDriver { Rows = 1 };
        var log = new ReactionLog();
        var command = NewCommand(driver);

        await Assert
            .That(async () =>
                await Read(command, new CountingMaterializer(log, failsAt: 1), log, asynchronous)
            )
            .Throws<FormatException>();

        await Assert.That(log.Reactions).IsEqualTo(0);
        await Assert.That(driver.Events).IsEqualTo("open,execute,read,close");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACloseFailureAfterAMaterializerFailureKeepsTheMaterializerFailureAndReacts(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver { Rows = 1, FailsClose = true };
        var log = new ReactionLog();
        var command = NewCommand(driver);

        await Assert
            .That(async () =>
                await Read(command, new CountingMaterializer(log, failsAt: 1), log, asynchronous)
            )
            .Throws<FormatException>();

        await Assert.That(log.Reactions).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACloseFailureAlonePropagatesAndReacts(bool asynchronous)
    {
        var driver = new ScriptedDriver { Rows = 2, FailsClose = true };
        var log = new ReactionLog();
        var command = NewCommand(driver);

        await Assert
            .That(async () => await Read(command, new CountingMaterializer(log), log, asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected close failure.");

        await Assert.That(log.Reactions).IsEqualTo(1);
        await Assert.That(log.RowsTaken).IsEqualTo(2);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ReadingStopsWhenTheMaterializerSaysSo(bool asynchronous)
    {
        var driver = new ScriptedDriver { Rows = 3 };
        var log = new ReactionLog();
        var command = NewCommand(driver);

        var rows = await Read(
            command,
            new CountingMaterializer(log, stopAfter: 2),
            log,
            asynchronous
        );

        await Assert.That(rows).IsEqualTo(2);
        await Assert.That(driver.Events).IsEqualTo("open,execute,read,read,close");
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    private static QueryCommand NewCommand(ScriptedDriver driver)
    {
        var connection = new SessionConnection(new ScriptedDataSource(driver));

        return new QueryCommand(connection, connection.CreateCommand(), null);
    }

    private static async ValueTask<int> Read(
        QueryCommand command,
        CountingMaterializer materializer,
        ReactionLog log,
        bool asynchronous
    ) =>
        asynchronous
            ? await command.ReadAsync<int, CountingMaterializer, RecordingReaction>(
                materializer,
                new RecordingReaction(log),
                CommandBehavior.Default,
                CancellationToken.None
            )
            : command.Read<int, CountingMaterializer, RecordingReaction>(
                materializer,
                new RecordingReaction(log),
                CommandBehavior.Default
            );

    private static async ValueTask<int> ExecuteNonQuery(QueryCommand command, bool asynchronous) =>
        asynchronous
            ? await command.ExecuteNonQueryAsync(CancellationToken.None)
            : command.ExecuteNonQuery();

    /// <summary>An owner that only detaches the transaction when it ends, as the session does.</summary>
    private sealed class DetachingOwner(SessionConnection connection) : ITransactionOwner
    {
        public void FlushBeforeCommit() { }

        public ValueTask FlushBeforeCommitAsync(CancellationToken cancellationToken) =>
            ValueTask.CompletedTask;

        public void TransactionEnded(SessionTransaction transaction, bool committed) =>
            connection.Detach(transaction.Transaction);
    }
}
