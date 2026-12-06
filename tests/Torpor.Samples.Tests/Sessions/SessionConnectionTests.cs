using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// ADR-0006, Decision 3: the session keeps one connection object from its first command to its
/// dispose. A first open that failed or was cancelled is retried on that object; a connection that
/// opened and is no longer open is never reopened.
/// </summary>
public sealed class SessionConnectionTests
{
    private const string NotReopened =
        "The session's connection opened and is no longer open; a session never reopens it. Dispose the session and open a new one.";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    public async Task AFirstOpenThatFailsIsRetriedOnTheSameConnection(
        SessionApi api,
        bool cancelled
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var created = scenario.Database.ConnectionsCreated;

        if (cancelled)
        {
            scenario.Database.CancelsOpen();
        }
        else
        {
            scenario.Database.FailsOpen();
        }

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<Exception>()
            .WithMessageContaining(
                cancelled ? "Injected open cancellation" : "Injected open failure"
            );

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "placed", null, null));

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(order).IsNotNull();
        await Assert.That(scenario.Database.ConnectionsCreated - created).IsEqualTo(1);

        await Assert
            .That(scenario.Database.Events)
            .IsEqualTo(cancelled ? "open-cancelled,open" : "open-failed,open");
    }

    /// <summary>
    /// After the break, every operation that needs the connection throws before any I/O, whatever
    /// the flush's execution: one statement in autocommit, then several writes, as an atomic batch
    /// or in the implicit transaction. What needs no connection keeps working, and the session is
    /// not discarded (ADR-0006, Decision 3).
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    public async Task ABrokenConnectionIsNeverReopened(SessionApi api, bool atomicBatches)
    {
        var scenario = new SessionScenario(batching: atomicBatches ? WriteBatching.Atomic : null);
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "placed", null, null));

        var loaded = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        scenario.Database.FailsCommand(breaksConnection: true);

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Guid.NewGuid())))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected failure");

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Guid.NewGuid())))
            .Throws<InvalidOperationException>()
            .WithMessage(NotReopened);

        await Assert
            .That(async () => await session.Begin(api))
            .Throws<InvalidOperationException>()
            .WithMessage(NotReopened);

        // One write: a statement in autocommit, refused before it is sent.
        session.Add(SessionScenario.NewOrder(Guid.NewGuid()));

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessage(NotReopened);

        // What needs no connection still works, so the refusal did not discard the session.
        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .IsSameReferenceAs(loaded);

        session.Add(SessionScenario.NewOrder(Guid.NewGuid()));

        // Two writes: an atomic batch, or the implicit transaction, which needs the connection too.
        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessage(NotReopened);

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .IsSameReferenceAs(loaded);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,broken");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Batches).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    public async Task AFirstOpenForABatchThatFailsIsRetriedOnTheSameConnection(
        SessionApi api,
        bool cancelled
    )
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        await using var session = scenario.Factory.OpenSession();
        var created = scenario.Database.ConnectionsCreated;

        session.Add(SessionScenario.NewOrder(Guid.NewGuid()));
        session.Add(SessionScenario.NewOrder(Guid.NewGuid()));

        if (cancelled)
        {
            scenario.Database.CancelsOpen();
        }
        else
        {
            scenario.Database.FailsOpen();
        }

        await Assert.That(async () => await session.Flush(api)).Throws<Exception>();

        await session.Flush(api);

        await Assert.That(scenario.Database.Batches).IsEqualTo(1);
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.ConnectionsCreated - created).IsEqualTo(1);

        await Assert
            .That(scenario.Database.Events)
            .IsEqualTo(cancelled ? "open-cancelled,open" : "open-failed,open");
    }
}
