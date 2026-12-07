using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// The session's <see cref="FlushMode"/> (ADR-0006, Decision 9): its default, its validation, and
/// whether a commit flushes first. Native statements are covered by the query tests.
/// </summary>
public sealed class FlushModeTests
{
    private const string InsertOrder =
        "INSERT INTO \"orders\" (\"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\") "
        + "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    public async Task ASessionStartsInAutoMode()
    {
        await using var session = new SessionScenario().Factory.OpenSession();

        await Assert.That(session.FlushMode).IsEqualTo(FlushMode.Auto);
    }

    [Test]
    [Arguments(FlushMode.Commit)]
    [Arguments(FlushMode.Manual)]
    [Arguments(FlushMode.Auto)]
    public async Task TheModeCanBeSetAtAnyTime(FlushMode mode)
    {
        await using var session = new SessionScenario().Factory.OpenSession();

        session.FlushMode = mode;

        await Assert.That(session.FlushMode).IsEqualTo(mode);
    }

    [Test]
    public async Task AnUndefinedModeIsRejectedAndTheModeIsKept()
    {
        await using var session = new SessionScenario().Factory.OpenSession();

        session.FlushMode = FlushMode.Commit;

        await Assert
            .That(() => session.FlushMode = (FlushMode)42)
            .Throws<ArgumentOutOfRangeException>()
            .WithParameterName("value");

        await Assert.That(session.FlushMode).IsEqualTo(FlushMode.Commit);
    }

    [Test]
    public async Task SettingTheModeOfADisposedSessionThrowsButReadingItDoesNot()
    {
        var session = new SessionScenario().Factory.OpenSession();

        session.FlushMode = FlushMode.Commit;
        await session.DisposeAsync();

        await Assert.That(session.FlushMode).IsEqualTo(FlushMode.Commit);

        await Assert
            .That(() => session.FlushMode = FlushMode.Manual)
            .Throws<ObjectDisposedException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SettingTheModeOfADiscardedSessionThrowsButReadingItDoesNot(SessionApi api)
    {
        await using var session = new SessionScenario().Factory.OpenSession();
        var transaction = await session.Begin(api);

        await transaction.Rollback(api);

        await Assert.That(session.FlushMode).IsEqualTo(FlushMode.Auto);

        await Assert
            .That(() => session.FlushMode = FlushMode.Manual)
            .Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CommitModeFlushesAtCommit(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.FlushMode = FlushMode.Commit;

        await using (var transaction = await session.Begin(api))
        {
            session.Add(SessionScenario.NewOrder(Id));
            await transaction.Commit(api);
        }

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Persisted[0].Sql).IsEqualTo(InsertOrder);
    }

    /// <summary>
    /// A token cancelled at the call stops the commit before any I/O under every mode, including
    /// <see cref="FlushMode.Manual"/>, whose commit does not flush: the transaction stays active,
    /// the session stays usable, and the transaction can still commit.
    /// </summary>
    [Test]
    [Arguments(FlushMode.Auto)]
    [Arguments(FlushMode.Commit)]
    [Arguments(FlushMode.Manual)]
    public async Task ACancelledCommitSendsNothingAndKeepsTheTransactionActive(FlushMode mode)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        using var cancelled = new CancellationTokenSource();

        session.FlushMode = mode;
        await cancelled.CancelAsync();

        await using var transaction = await session.BeginTransactionAsync();

        await Assert
            .That(async () => await transaction.CommitAsync(cancelled.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin");

        session.Add(SessionScenario.NewOrder(Id));
        session.Flush();
        await transaction.CommitAsync();

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(1);
    }

    /// <summary>
    /// NHibernate parity (observed: <c>ManualKeepsTheChangesPendingAfterACommitForALaterFlush</c>):
    /// a commit under <see cref="FlushMode.Manual"/> writes nothing, and a later flush writes the
    /// change.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManualModeDoesNotFlushAtCommitAndKeepsTheChangePending(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.FlushMode = FlushMode.Manual;

        await using (var transaction = await session.Begin(api))
        {
            session.Add(SessionScenario.NewOrder(Id));
            await transaction.Commit(api);
        }

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(scenario.Database.Commands).IsEmpty();

        await session.Flush(api);

        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Persisted[0].Sql).IsEqualTo(InsertOrder);
    }
}
