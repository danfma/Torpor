using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Tests.Sessions.Stateless;

namespace Torpor.Tests.Sessions.Transactions;

/// <summary>
/// What each way a transaction ends does to an <see cref="ISession"/> (ADR-0033, Decision 3): a unit
/// of work keeps snapshots of writes the database may no longer hold, so every outcome but a commit
/// discards it, unlike the stateless session, which an explicit rollback leaves open.
/// </summary>
public sealed class SessionOutcomeTests
{
    [Test]
    public async Task ACommitLeavesTheSessionOpen()
    {
        var world = new StatelessWorld();
        await using var session = world.Factory.OpenSession();

        session.BeginTransaction().Commit();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    public async Task AnExplicitRollbackFaultsTheSession()
    {
        var world = new StatelessWorld();
        await using var session = world.Factory.OpenSession();

        session.BeginTransaction().Rollback();

        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    public async Task DisposingTheTransactionWithoutACommitFaultsTheSession()
    {
        var world = new StatelessWorld();
        await using var session = world.Factory.OpenSession();

        session.BeginTransaction().Dispose();

        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    public async Task AFailedCommitFaultsTheSession()
    {
        var world = new StatelessWorld();
        await using var session = world.Factory.OpenSession();
        var transaction = session.BeginTransaction();

        world.Driver.FailsCommit = true;

        await Assert.That(transaction.Commit).Throws<InvalidOperationException>();
        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    public async Task AFailedRollbackFaultsTheSession()
    {
        var world = new StatelessWorld();
        await using var session = world.Factory.OpenSession();
        var transaction = session.BeginTransaction();

        world.Driver.FailsRollback = true;

        await Assert.That(transaction.Rollback).Throws<InvalidOperationException>();
        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
    }
}
