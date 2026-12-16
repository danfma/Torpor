using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>Where a stateless session writes: on its own, in its own transaction, or in the application's.</summary>
public enum StatelessPlace
{
    Outside,
    OwnTransaction,
    Supplied,
}

/// <summary>What a failure left: the state of the session and whether its transaction can still commit.</summary>
internal readonly record struct Settled(SessionState State, bool RollbackOnly);

/// <summary>A stateless session in one of the three places a failure can happen in.</summary>
internal sealed class StatelessScene : IAsyncDisposable
{
    private readonly StatelessPlace _place;
    private readonly ScriptedConnection? _connection;
    private readonly ScriptedDriver _driver;

    private StatelessScene(
        StatelessPlace place,
        IStatelessSession session,
        ISessionTransaction? transaction,
        ScriptedConnection? connection,
        ScriptedDriver driver
    )
    {
        _place = place;
        Session = session;
        Transaction = transaction;
        _connection = connection;
        _driver = driver;
    }

    public IStatelessSession Session { get; }

    /// <summary>Gets the session's own transaction; <see langword="null"/> outside one and over a supplied one.</summary>
    public ISessionTransaction? Transaction { get; }

    public static async ValueTask<StatelessScene> Open(
        StatelessWorld world,
        StatelessPlace place,
        SessionApi api
    )
    {
        if (place == StatelessPlace.Supplied)
        {
            var connection = new ScriptedConnection(world.Driver);

            connection.Open();

            var transaction = connection.BeginTransaction();

            return new StatelessScene(
                place,
                world
                    .Factory.WithOptions()
                    .Connection(connection)
                    .Transaction(transaction)
                    .OpenStatelessSession(),
                null,
                connection,
                world.Driver
            );
        }

        var session = world.Open();

        return new StatelessScene(
            place,
            session,
            place == StatelessPlace.OwnTransaction ? await session.Begin(api) : null,
            null,
            world.Driver
        );
    }

    /// <summary>The state the failure left, and whether the transaction can still commit.</summary>
    public async ValueTask AssertSettled(SessionState expected, bool rollbackOnly, SessionApi api)
    {
        await Assert.That(Session.State).IsEqualTo(expected);

        if (_place == StatelessPlace.OwnTransaction)
        {
            if (rollbackOnly)
            {
                await Assert
                    .That(async () => await Transaction!.Commit(api))
                    .Throws<InvalidOperationException>()
                    .WithMessageContaining("rollback-only");
            }
            else
            {
                await AssertCommittable(api);
            }
        }
    }

    public ValueTask AssertSettled(Settled expected, SessionApi api) =>
        AssertSettled(expected.State, expected.RollbackOnly, api);

    public async ValueTask AssertCommittable(SessionApi api)
    {
        if (Transaction is not null)
        {
            await Transaction.Commit(api);
            await Assert.That(_driver.Commits).IsEqualTo(1);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Session.DisposeAsync();

        _connection?.Dispose();
    }
}
