using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions;

/// <summary>
/// ADR-0006, Decision 3: creating the session's connection is split from opening it, a failed or
/// cancelled first open is retried on the same object, and an opened connection that is no longer
/// open is never reopened.
/// </summary>
public sealed class SessionConnectionTests
{
    private const string NotReopened =
        "The session's connection opened and is no longer open; a session never reopens it. Dispose the session and open a new one.";

    [Test]
    public async Task CreatingACommandCreatesTheConnectionWithoutOpeningIt()
    {
        var driver = new ScriptedDriver();
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));

        using var command = connection.CreateCommand();

        await Assert.That(driver.ConnectionsCreated).IsEqualTo(1);
        await Assert.That(driver.Events).IsEqualTo("");
        await Assert.That(connection.IsOpen).IsFalse();

        connection.OpenFor(command);

        await Assert.That(driver.Events).IsEqualTo("open");
        await Assert.That(connection.IsOpen).IsTrue();
    }

    [Test]
    public async Task ACancelledFirstOpenIsRetriedOnTheSameConnection()
    {
        var driver = new ScriptedDriver();
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        using var command = connection.CreateCommand();
        using var cancelled = new CancellationTokenSource();

        await cancelled.CancelAsync();

        await Assert
            .That(async () => await connection.OpenForAsync(command, cancelled.Token))
            .Throws<OperationCanceledException>();

        await connection.OpenForAsync(command, CancellationToken.None);

        await Assert.That(driver.ConnectionsCreated).IsEqualTo(1);
        await Assert.That(driver.Events).IsEqualTo("open");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AConnectionThatIsNoLongerOpenIsNeverReopened(bool asynchronous)
    {
        var driver = new ScriptedDriver();
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        using var command = connection.CreateCommand();

        connection.OpenFor(command);
        driver.Broken = true;

        await Assert
            .That(async () => await OpenFor(connection, command, asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage(NotReopened);

        await Assert
            .That(async () => await Begin(connection, asynchronous))
            .Throws<InvalidOperationException>()
            .WithMessage(NotReopened);

        await Assert.That(driver.Events).IsEqualTo("open");
    }

    [Test]
    public async Task UseAfterDisposeThrowsInsteadOfCreatingAnotherConnection()
    {
        var driver = new ScriptedDriver();
        var connection = new OwnedConnection(new ScriptedDataSource(driver));
        using var command = connection.CreateCommand();

        connection.OpenFor(command);
        connection.Dispose();

        await Assert.That(connection.CreateCommand).Throws<ObjectDisposedException>();
        await Assert.That(() => connection.OpenFor(command)).Throws<ObjectDisposedException>();
        await Assert.That(connection.BeginTransaction).Throws<ObjectDisposedException>();
        await Assert.That(driver.ConnectionsCreated).IsEqualTo(1);
    }

    private static async ValueTask OpenFor(
        SessionConnection connection,
        DbCommand command,
        bool asynchronous
    )
    {
        if (asynchronous)
        {
            await connection.OpenForAsync(command, CancellationToken.None);

            return;
        }

        connection.OpenFor(command);
    }

    private static async ValueTask Begin(SessionConnection connection, bool asynchronous)
    {
        if (asynchronous)
        {
            await connection.BeginTransactionAsync(CancellationToken.None);

            return;
        }

        connection.BeginTransaction();
    }
}
