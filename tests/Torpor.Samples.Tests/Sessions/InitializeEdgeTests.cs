using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Albums;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Publishing;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Publishing.Keys;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Albums.AlbumScenario;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// The edges of <c>Initialize</c> and a query's fetch of references (ADR-0022, Decision 4): inside a
/// user transaction, cancelled, failing, with a data error that must fault the task rather than throw,
/// two fetches in one run, and what a call allocates when every target is tracked.
/// </summary>
[NotInParallel]
public sealed class InitializeEdgeTests
{
    private static readonly Guid FirstOrder = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964f1");
    private static readonly Guid Ana = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964f1");

    [Test]
    public async Task InsideAUserTransactionADanglingKeyFailsTheCallAndTheSessionStaysUsable()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));
        scenario.Database.ReturnsNoRow(["id", "name", "xmin"]);
        scenario.Database.ReturnsRow(CustomerRow());

        await using var session = scenario.Factory.OpenSession();
        await using var transaction = session.BeginTransaction();
        var order = session.Get<Order, OrderId>(OrderId.From(FirstOrder))!;

        await Assert
            .That(() => session.Initialize(order, OrderAssociations.Customer))
            .Throws<ObjectNotFoundException>();
        await Assert.That(order.Customer.IsLoaded).IsFalse();

        // Not a driver failure: the transaction is untouched and the same call now succeeds.
        session.Initialize(order, OrderAssociations.Customer);

        await Assert.That(order.Customer.Target.Name).IsEqualTo("Ana");
    }

    [Test]
    public async Task ACancelledTokenSendsNothingAndCancelsTheTask()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(OrderId.From(FirstOrder))!;
        using var source = new CancellationTokenSource();

        await source.CancelAsync();

        await Assert
            .That(async () =>
                await session.InitializeAsync(order, OrderAssociations.Customer, source.Token)
            )
            .Throws<OperationCanceledException>();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailingStatementDropsTheStagingSoNothingIsTrackedAndNoFieldIsWritten(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));

        await using var session = scenario.Factory.OpenSession();
        var order = (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!;

        scenario.Database.FailsCommand(0, new OperationCanceledException());

        await Assert
            .That(async () => await session.Initialize(api, order, OrderAssociations.Customer))
            .Throws<OperationCanceledException>();
        await Assert.That(order.Customer.IsLoaded).IsFalse();

        // Nothing of the failed call is tracked: a Get asks the database again.
        scenario.Database.ReturnsRow(CustomerRow());
        _ = await session.Get<Customer, CustomerId>(api, CustomerId.From(Ana));

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task ADataErrorFaultsTheTaskAndOnlyAUsageErrorThrowsSynchronously()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(CustomerRow());
        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));

        await using var session = scenario.Factory.OpenSession();
        var customer = session.Get<Customer, CustomerId>(CustomerId.From(Ana))!;
        var order = session.Get<Order, OrderId>(OrderId.From(FirstOrder))!;

        session.Delete(customer);

        // A removed target is a data error: the call returns a faulted task.
        var pending = default(ValueTask);
        var thrown = Record(() =>
            pending = session.InitializeAsync(order, OrderAssociations.Customer)
        );

        await Assert.That(thrown).IsNull();
        await Assert.That(async () => await pending).Throws<ObjectNotFoundException>();

        // A usage error throws from the call itself.
        await Assert
            .That(async () =>
                await session.InitializeAsync((Order)null!, OrderAssociations.Customer)
            )
            .Throws<ArgumentNullException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TwoFetchesOfOneCallRunInOrderAndFillBothTheReferenceAndTheCollection(
        SessionApi api
    )
    {
        var scenario = Open();
        var albumA = Guid.Parse("a0000000-0000-0000-0000-00000000000a");
        var albumB = Guid.Parse("a0000000-0000-0000-0000-00000000000b");
        var trackA = Id(1);
        var trackB = Id(2);

        scenario.Database.ReturnsRows(TrackRow(trackA, "A", albumA), [Values(trackB, "B", albumB)]);
        scenario.Database.ReturnsRows(AlbumRow(albumA, "First"), [Values(albumB, "Second")]);
        scenario.Database.ReturnsNoRow(["id", "name", "track_id"]);

        await using var session = scenario.Factory.OpenSession();

        var query = session
            .Query<Track>()
            .Fetch(TrackAssociations.Album)
            .Fetch(TrackAssociations.Credits);

        var tracks = api == SessionApi.Async ? await query.ListAsync() : query.List();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert.That(tracks.All(track => track.Album.IsLoaded)).IsTrue();
        await Assert.That(tracks[1].Album.Target.Id).IsEqualTo(albumB);
        await Assert
            .That(tracks.All(track => LazyCollections.IsInitialized(track.Credits)))
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASecondReferenceToTheSameTargetTypeInOneCallAsksOnlyForWhatTheFirstDidNot(
        SessionApi api
    )
    {
        var first = Guid.Parse("b0000000-0000-0000-0000-00000000000a");
        var gift = Guid.Parse("c0000000-0000-0000-0000-00000000000c");
        var scenario = new SessionScenario(catalog =>
        {
            catalog.Add<GiftPersistence, Gift, Guid, GiftSnapshot>();
            catalog.Add<VoucherPersistence, Voucher, Guid, VoucherSnapshot>();
            catalog.Add<RedemptionPersistence, Redemption, Guid, RedemptionSnapshot>();
        });

        // The giver and the receiver are the same voucher.
        scenario.Database.ReturnsRow([("id", gift), ("giver_id", first), ("receiver_id", first)]);
        scenario.Database.ReturnsRow([("id", first), ("code", "A")]);

        await using var session = scenario.Factory.OpenSession();

        var query = session
            .Query<Gift>()
            .Fetch(GiftAssociations.Giver)
            .Fetch(GiftAssociations.Receiver);

        var gifts = api == SessionApi.Async ? await query.ListAsync() : query.List();

        // The giver's fetch read the voucher into the call's staging; the receiver's found it there.
        await Assert.That(gifts[0].Giver.Target.Code).IsEqualTo("A");
        await Assert
            .That(ReferenceEquals(gifts[0].Receiver.Target, gifts[0].Giver.Target))
            .IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task InitializingAnOwnerWhoseTargetIsTrackedAllocatesLittle()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(CustomerRow());
        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));

        await using var session = scenario.Factory.OpenSession();
        _ = session.Get<Customer, CustomerId>(CustomerId.From(Ana));
        var order = session.Get<Order, OrderId>(OrderId.From(FirstOrder))!;

        // Warm up: the first call JITs and creates the session's reader.
        session.Initialize(order, OrderAssociations.Customer);

        var bytes = Allocated(() =>
        {
            for (var i = 0; i < 100; i++)
            {
                session.Initialize(order, OrderAssociations.Customer);
            }
        });

        // One owner whose target is tracked: the owner list, the scope, the two visitors, the fetch, its
        // resolution and the staging (about 450 B measured); no enumerator, no set, no dictionary, no list of keys.
        await Assert.That(bytes / 100).IsLessThanOrEqualTo(512);
    }

    private static long Allocated(Action work)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();

        work();

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static Exception? Record(Action action)
    {
        try
        {
            action();

            return null;
        }
        catch (Exception exception)
        {
            return exception;
        }
    }

    private static (string Name, object? Value)[] CustomerRow() =>
        [("id", Ana), ("name", "Ana"), ("xmin", 17u)];
}
