using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Transactions;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// The native-statement I/O boundary of <see cref="QueryCommand"/> (ADR-0006, Decision 10): which
/// failures apply the statement's reaction, which exception propagates when closing the reader
/// fails, and that the command is disposed whatever happens. A recording reaction stands for any
/// reaction; the rollback-only one QueryCommand chooses is checked directly, including for a
/// transaction begun after the command was prepared, which no public API reaches yet.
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
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var transaction = Begin(connection);
        var transactions = new UserTransaction { Current = transaction };
        var command = new QueryCommand(connection, connection.CreateCommand(), transactions);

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
    public async Task ATransactionBegunAfterTheCommandWasPreparedJoinsItAndBecomesRollbackOnly(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver { Rows = 1, FailsReadAt = 0 };
        var log = new ReactionLog();
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var transactions = new UserTransaction();

        // As a native query is built before it executes: the transaction begins in between.
        var command = new QueryCommand(connection, connection.CreateCommand(), transactions);
        var transaction = Begin(connection);

        transactions.Current = transaction;

        await Assert
            .That(async () => await Read(command, new CountingMaterializer(log), asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage("Injected read failure.");

        await Assert.That(driver.Events).IsEqualTo("open,begin,execute-in-transaction,close");
        await Assert
            .That(transaction.Commit)
            .Throws<InvalidOperationException>()
            .WithMessage(RollbackOnly);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task APreCancelledTokenOnAnOpenConnectionLeavesTheTransactionCommittable(
        bool nonQuery
    )
    {
        var driver = new ScriptedDriver { Rows = 1 };
        var log = new ReactionLog();
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var transaction = Begin(connection);
        var transactions = new UserTransaction { Current = transaction };
        var command = new QueryCommand(connection, connection.CreateCommand(), transactions);
        using var cancelled = new CancellationTokenSource();

        await cancelled.CancelAsync();

        // The connection is already open, so opening checks no token: the check before the
        // execution must, outside the boundary (ADR-0006, Decision 10).
        await Assert
            .That(async () =>
            {
                if (nonQuery)
                {
                    await command.ExecuteNonQueryAsync(cancelled.Token);

                    return;
                }

                await command.ReadAsync<int, CountingMaterializer>(
                    new CountingMaterializer(log),
                    CommandBehavior.Default,
                    cancelled.Token
                );
            })
            .Throws<OperationCanceledException>();

        transaction.Commit();

        await Assert.That(driver.Events).IsEqualTo("open,begin");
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
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var created = connection.CreateCommand();
        var transaction = Begin(connection);
        var transactions = new UserTransaction { Current = transaction };

        var affected = await ExecuteNonQuery(
            new QueryCommand(connection, created, transactions),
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
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await Read(NewCommand(connection), new CountingMaterializer(log), log, asynchronous)
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected open failure.");

        await Assert.That(log.Reactions).IsEqualTo(0);
        await Assert.That(log.Begun).IsEqualTo(0);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailedExecutionReacts(bool asynchronous)
    {
        var driver = new ScriptedDriver { FailsExecute = true };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await Read(NewCommand(connection), new CountingMaterializer(log), log, asynchronous)
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected execute failure.");

        await Assert.That(log.Reactions).IsEqualTo(1);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TheMaterializerBeginsBeforeTheFirstReadEvenForAnEmptyResult(bool asynchronous)
    {
        var driver = new ScriptedDriver { Rows = 0 };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);

        var rows = await Read(
            NewCommand(connection),
            new CountingMaterializer(log),
            log,
            asynchronous
        );

        await Assert.That(rows).IsEqualTo(0);
        await Assert.That(log.Begun).IsEqualTo(1);
        await Assert.That(driver.Events).IsEqualTo("open,execute,read,close");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailureToBeginClosesTheReaderWithoutReacting(bool asynchronous)
    {
        var driver = new ScriptedDriver { Rows = 1 };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);

        // A column check that rejects the result is client-side: the database is untouched.
        await Assert
            .That(async () =>
                await Read(
                    NewCommand(connection),
                    new CountingMaterializer(log, failsToBegin: true),
                    log,
                    asynchronous
                )
            )
            .Throws<FormatException>()
            .WithMessage("Injected begin failure.");

        await Assert.That(log.Reactions).IsEqualTo(0);
        await Assert.That(driver.Events).IsEqualTo("open,execute,close");
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailedReadReactsAgainstTheLiveState(bool asynchronous)
    {
        var driver = new ScriptedDriver { Rows = 3, FailsReadAt = 1 };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await Read(NewCommand(connection), new CountingMaterializer(log), log, asynchronous)
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected read failure.");

        // The reaction sees the row taken after the command started, not a snapshot of its start.
        await Assert.That(log.Reactions).IsEqualTo(1);
        await Assert.That(log.RowsTakenAtLastReaction).IsEqualTo(1);
        await Assert.That(driver.Events).IsEqualTo("open,execute,read,close");
    }

    [Test]
    public async Task ACancellationWhileReadingReacts()
    {
        var driver = new ScriptedDriver { Rows = 3 };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);
        using var cancellation = new CancellationTokenSource();

        // The caller gives up after the first row: the driver's next read is cancelled, which on a
        // server statement aborts the PostgreSQL transaction (ADR-0006, Decision 10).
        await Assert
            .That(async () =>
                await NewCommand(connection)
                    .ReadAsync<int, CountingMaterializer, RecordingReaction>(
                        new CountingMaterializer(log, cancelsOnTake: cancellation),
                        new RecordingReaction(log),
                        CommandBehavior.Default,
                        cancellation.Token
                    )
            )
            .Throws<OperationCanceledException>();

        await Assert.That(log.Reactions).IsEqualTo(1);
        await Assert.That(log.RowsTaken).IsEqualTo(1);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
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
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await Read(NewCommand(connection), new CountingMaterializer(log), log, asynchronous)
            )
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
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await Read(
                    NewCommand(connection),
                    new CountingMaterializer(log, failsAt: 1),
                    log,
                    asynchronous
                )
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
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await Read(
                    NewCommand(connection),
                    new CountingMaterializer(log, failsAt: 1),
                    log,
                    asynchronous
                )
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
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await Read(NewCommand(connection), new CountingMaterializer(log), log, asynchronous)
            )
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
        using var connection = NewConnection(driver);

        var rows = await Read(
            NewCommand(connection),
            new CountingMaterializer(log, stopAfter: 2),
            log,
            asynchronous
        );

        await Assert.That(rows).IsEqualTo(2);
        await Assert.That(driver.Events).IsEqualTo("open,execute,read,read,close");
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    /// <summary>
    /// A reaction that covers the whole statement also reacts to what fails after the driver was
    /// invoked (the materializer, its result, the close, the command's disposal): the original
    /// exception surfaces, the guard is released and the command is disposed.
    /// </summary>
    [Test]
    [Arguments(false, "begin")]
    [Arguments(true, "begin")]
    [Arguments(false, "take")]
    [Arguments(true, "take")]
    [Arguments(false, "result")]
    [Arguments(true, "result")]
    public async Task ACoveringReactionReactsToAMaterializerFailure(
        bool asynchronous,
        string failure
    )
    {
        var driver = new ScriptedDriver { Rows = 1 };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);

        var materializer = new CountingMaterializer(
            log,
            failsAt: failure == "take" ? 1 : 0,
            failsToBegin: failure == "begin",
            failsInResult: failure == "result"
        );

        await Assert
            .That(async () =>
                await ReadCovering(NewCommand(connection), materializer, log, asynchronous)
            )
            .Throws<FormatException>();

        await Assert.That(log.Reactions).IsGreaterThanOrEqualTo(1);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
        await Assert.That(() => connection.Guard.ThrowIfReading()).ThrowsNothing();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACoveringReactionReactsToACloseFailure(bool asynchronous)
    {
        var driver = new ScriptedDriver { Rows = 1, FailsClose = true };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await ReadCovering(
                    NewCommand(connection),
                    new CountingMaterializer(log),
                    log,
                    asynchronous
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected close failure.");

        await Assert.That(log.Reactions).IsGreaterThanOrEqualTo(1);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
        await Assert.That(() => connection.Guard.ThrowIfReading()).ThrowsNothing();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACoveringReactionReactsToACommandDisposeFailureAfterARead(bool asynchronous)
    {
        var driver = new ScriptedDriver { Rows = 1, FailsCommandDispose = true };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await ReadCovering(
                    NewCommand(connection),
                    new CountingMaterializer(log),
                    log,
                    asynchronous
                )
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected command dispose failure.");

        await Assert.That(log.Reactions).IsEqualTo(1);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
        await Assert.That(() => connection.Guard.ThrowIfReading()).ThrowsNothing();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACoveringReactionReactsToACommandDisposeFailureAfterANonQuery(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver { FailsCommandDispose = true };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);
        var command = NewCommand(connection);

        await Assert
            .That(async () =>
                asynchronous
                    ? await command.ExecuteNonQueryAsync(
                        new CoveringRecordingReaction(log),
                        CancellationToken.None
                    )
                    : command.ExecuteNonQuery(new CoveringRecordingReaction(log))
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected command dispose failure.");

        await Assert.That(log.Reactions).IsEqualTo(1);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
        await Assert.That(() => connection.Guard.ThrowIfReading()).ThrowsNothing();
    }

    /// <summary>Only a reaction that opts in covers the disposal: the others run the code they always ran.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AReactionThatDoesNotCoverTheStatementIgnoresACommandDisposeFailure(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver { Rows = 1, FailsCommandDispose = true };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await Read(NewCommand(connection), new CountingMaterializer(log), log, asynchronous)
            )
            .Throws<InvalidOperationException>()
            .WithMessage("Injected command dispose failure.");

        await Assert.That(log.Reactions).IsEqualTo(0);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    /// <summary>What comes before the driver's invocation is outside the boundary, whatever the reaction.</summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACoveringReactionDoesNotReactToAFailedOpen(bool asynchronous)
    {
        var driver = new ScriptedDriver { FailsOpen = true, FailsCommandDispose = true };
        var log = new ReactionLog();
        using var connection = NewConnection(driver);

        await Assert
            .That(async () =>
                await ReadCovering(
                    NewCommand(connection),
                    new CountingMaterializer(log),
                    log,
                    asynchronous
                )
            )
            .Throws<InvalidOperationException>();

        await Assert.That(log.Reactions).IsEqualTo(0);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    private static OwnedConnection NewConnection(ScriptedDriver driver) =>
        new OwnedConnection(new ScriptedDataSource(driver));

    private static QueryCommand NewCommand(SessionConnection connection) =>
        new(connection, connection.CreateCommand(), new UserTransaction());

    private static SessionTransaction Begin(SessionConnection connection) =>
        new(new DetachingOwner(connection), connection, connection.BeginTransaction());

    /// <summary>Reads with a recording reaction, which stands for any reaction.</summary>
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

    /// <summary>Reads with a recording reaction that covers the whole statement.</summary>
    private static async ValueTask<int> ReadCovering(
        QueryCommand command,
        CountingMaterializer materializer,
        ReactionLog log,
        bool asynchronous
    ) =>
        asynchronous
            ? await command.ReadAsync<int, CountingMaterializer, CoveringRecordingReaction>(
                materializer,
                new CoveringRecordingReaction(log),
                CommandBehavior.Default,
                CancellationToken.None
            )
            : command.Read<int, CountingMaterializer, CoveringRecordingReaction>(
                materializer,
                new CoveringRecordingReaction(log),
                CommandBehavior.Default
            );

    /// <summary>Reads with the reaction <see cref="QueryCommand"/> chooses: rollback-only.</summary>
    private static async ValueTask<int> Read(
        QueryCommand command,
        CountingMaterializer materializer,
        bool asynchronous
    ) =>
        asynchronous
            ? await command.ReadAsync<int, CountingMaterializer>(
                materializer,
                CommandBehavior.Default,
                CancellationToken.None
            )
            : command.Read<int, CountingMaterializer>(materializer, CommandBehavior.Default);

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

        public void TransactionEnded(SessionTransaction transaction, TransactionOutcome outcome) =>
            connection.Detach(transaction.Transaction);
    }
}
