using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Transactions;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The commit of a transaction a native statement's call began around itself (ADR-0006,
/// Decision 9): a transaction that is gone is an error that discards the session, never a silent
/// no-op, while a flush that began nothing still commits nothing.
/// </summary>
public sealed class ImplicitTransactionTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CommittingACallsTransactionThatIsGoneThrowsAndDiscardsTheSession(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver();
        using var connection = new SessionConnection(new ScriptedDataSource(driver));
        var discarded = false;
        var transaction = new ImplicitTransaction(connection, () => discarded = true);

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await transaction.CommitBegunAsync(CancellationToken.None);
                }
                else
                {
                    transaction.CommitBegun();
                }
            })
            .Throws<InvalidOperationException>()
            .WithMessageContaining("nothing was committed");

        await Assert.That(discarded).IsTrue();
        await Assert.That(driver.Events).IsEqualTo("");
    }

    [Test]
    public async Task AFlushThatBeganNothingCommitsNothing()
    {
        var driver = new ScriptedDriver();
        using var connection = new SessionConnection(new ScriptedDataSource(driver));
        var discarded = false;
        var transaction = new ImplicitTransaction(connection, () => discarded = true);

        transaction.Commit();
        await transaction.CommitAsync(CancellationToken.None);

        await Assert.That(discarded).IsFalse();
        await Assert.That(driver.Events).IsEqualTo("");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACallsTransactionStillActiveCommits(bool asynchronous)
    {
        var driver = new ScriptedDriver();
        using var connection = new SessionConnection(new ScriptedDataSource(driver));
        var transaction = new ImplicitTransaction(connection, () => { });

        transaction.EnsureStarted();

        if (asynchronous)
        {
            await transaction.CommitBegunAsync(CancellationToken.None);
        }
        else
        {
            transaction.CommitBegun();
        }

        await Assert.That(connection.InTransaction).IsFalse();
    }
}
