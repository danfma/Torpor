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

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ABrokenConnectionIsNeverReopened(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.FailsCommand(breaksConnection: true);

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected failure");

        // Every operation that needs the connection now throws before any I/O.
        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "placed", null, null));

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessage(NotReopened);

        await Assert
            .That(async () => await session.Begin(api))
            .Throws<InvalidOperationException>()
            .WithMessage(NotReopened);

        session.Add(SessionScenario.NewOrder(Guid.NewGuid()));

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessage(NotReopened);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,broken");
        await Assert.That(scenario.Database.Commands).IsEmpty();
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
