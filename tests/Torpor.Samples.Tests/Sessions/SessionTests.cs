using System;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Labels;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

public sealed class SessionTests
{
    private const string SelectOrder =
        "SELECT \"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\" "
        + "FROM \"orders\" WHERE \"id\" = $1";

    private const string InsertOrder =
        "INSERT INTO \"orders\" (\"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\") "
        + "VALUES ($1, $2, $3, $4, $5, $6, $7, $8)";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetLoadsTheRowOnceAndThenHitsTheIdentityMap(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "placed", "fragile", null));

        await using var session = scenario.Factory.OpenSession();

        var first = await session.Get<Order, OrderId>(api, OrderId.From(Id));
        var second = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(first).IsNotNull();
        await Assert.That(first!.Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(ReferenceEquals(first, second)).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands[0].Sql).IsEqualTo(SelectOrder);
        await Assert.That(scenario.Database.Commands[0].ParameterText).IsEqualTo($"Guid:{Id}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetOfAMissingRowReturnsNull(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsNoRow();

        await using var session = scenario.Factory.OpenSession();

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        await Assert.That(order).IsNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task AnIdentityMapHitCompletesSynchronouslyWithoutAllocating()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var id = OrderId.From(Id);

        session.Add(SessionScenario.NewOrder(Id));
        _ = await session.GetAsync<Order, OrderId>(id);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var pending = session.GetAsync<Order, OrderId>(id);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        await Assert.That(pending.IsCompletedSuccessfully).IsTrue();
        await Assert.That(await pending).IsNotNull();
        await Assert.That(allocated).IsEqualTo(0L);
        await Assert.That(scenario.Database.Events).IsEqualTo("");
    }

    [Test]
    public async Task ASyncIdentityMapHitDoesNotAllocate()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var id = OrderId.From(Id);

        session.Add(SessionScenario.NewOrder(Id));
        _ = session.Get<Order, OrderId>(id);

        var before = GC.GetAllocatedBytesForCurrentThread();
        var order = session.Get<Order, OrderId>(id);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        await Assert.That(order).IsNotNull();
        await Assert.That(allocated).IsEqualTo(0L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AddThenFlushInsertsOnceAndASecondFlushIssuesNothing(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        session.Add(order);

        await Assert.That(scenario.Database.Events).IsEqualTo("");

        await session.Flush(api);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands[0].Sql).IsEqualTo(InsertOrder);
        await Assert.That(scenario.Database.Commands[0].InTransaction).IsTrue();
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");

        await Assert
            .That(scenario.Database.Commands[0].ParameterText)
            .IsEqualTo(
                $"Guid:{Id} | String:2026-0042 | String:draft | String:NULL | DateTimeOffset:NULL | Int32:0 | Decimal:99.9 | String:BRL"
            );

        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .IsSameReferenceAs(order);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task FlushOfACleanEntityIssuesNoCommand(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();

        _ = await session.Get<Order, OrderId>(api, OrderId.From(Id));
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands[0].Sql).IsEqualTo(SelectOrder);

        // Nothing to write, so no implicit transaction either.
        await Assert.That(scenario.Database.Events).IsEqualTo("open");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ChangingOneFieldUpdatesOnlyThatColumnOnce(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", "fragile", null));

        await using var session = scenario.Factory.OpenSession();

        var order = await session.Get<Order, OrderId>(api, OrderId.From(Id));

        order!.Annotate("keep upright");
        await session.Flush(api);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);

        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo("UPDATE \"orders\" SET \"notes\" = $1 WHERE \"id\" = $2");

        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"String:keep upright | Guid:{Id}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OnlyOneTransactionIsActiveAtATime(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        await Assert
            .That(async () => await session.Begin(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("still active");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposingTheSessionRollsBackAndReleasesTheConnection(SessionApi api)
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();

        _ = await session.Begin(api);
        await session.Close(api);
        await session.Close(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback,close");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASessionThatDoesNoIoNeverOpensAConnection(SessionApi api)
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        _ = await session.Get<Order, OrderId>(api, OrderId.From(Id));
        await session.Close(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EveryMemberThrowsAfterDispose(SessionApi api)
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();
        var id = OrderId.From(Id);

        await session.Close(api);

        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, id))
            .Throws<ObjectDisposedException>();
        await Assert.That(async () => await session.Flush(api)).Throws<ObjectDisposedException>();
        await Assert.That(async () => await session.Begin(api)).Throws<ObjectDisposedException>();
        await Assert
            .That(() => session.Add(SessionScenario.NewOrder(Id)))
            .Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task AddingTheSameInstanceTwiceIsANoOp()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var order = SessionScenario.NewOrder(Id);

        session.Add(order);
        session.Add(order);
        session.Flush();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task AddingAnotherInstanceWithATrackedIdentifierThrows()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));

        await Assert
            .That(() => session.Add(SessionScenario.NewOrder(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already tracked");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnregisteredEntityNamesTheExpectedMapping(SessionApi api)
    {
        var scenario = new SessionScenario(global::Ordering.Persistence.TorporMappings.AddTo);
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () => await session.Get<Label, Guid>(api, Guid.NewGuid()))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'Torpor.Samples.Tests.Labels.Label' has no mapping")
            .And.WithMessageContaining("ClassMapping<Label>")
            .And.WithMessageContaining("LabelMapping");

        await Assert
            .That(() => session.Add(new Label(Guid.NewGuid())))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("LabelMapping");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AWrongIdentifierTypeNamesTheRealOne(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        // Also after the entity's tracker exists, so the cached tracker cannot hide the mismatch.
        session.Add(SessionScenario.NewOrder(Id));

        await Assert
            .That(async () => await session.Get<Order, Guid>(api, Id))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'Ordering.Domain.Orders.OrderId'");

        // And on first use of the entity, through the catalog.
        await using var fresh = scenario.Factory.OpenSession();

        await Assert
            .That(async () => await fresh.Get<Order, Guid>(api, Id))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'Ordering.Domain.Orders.OrderId'");
    }

    [Test]
    public async Task TheFactoryFreezesTheCatalog()
    {
        var registered = default(MappingCatalog);

        var scenario = new SessionScenario(catalog =>
        {
            global::Ordering.Persistence.TorporMappings.AddTo(catalog);
            registered = catalog;
        });

        registered!.Add<LabelPersistence, Label, Guid, LabelSnapshot>();

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(() => session.Get<Label, Guid>(Guid.NewGuid()))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("has no mapping");
    }

    [Test]
    public async Task ADuplicateRegistrationFailsTheBuild()
    {
        await Assert
            .That(() =>
                new SessionScenario(catalog =>
                {
                    global::Ordering.Persistence.TorporMappings.AddTo(catalog);
                    global::Ordering.Persistence.TorporMappings.AddTo(catalog);
                })
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'Ordering.Domain.Orders.Order' is already registered");
    }

    [Test]
    public async Task TheBuildVerifiesEveryMapping()
    {
        // This assembly's registry holds the deliberately mismatched mappings.
        var error = await Assert
            .That(() => new SessionScenario(global::Torpor.Samples.Tests.TorporMappings.AddTo))
            .Throws<AggregateException>();

        await Assert.That(error!.InnerExceptions).Count().IsEqualTo(2);
    }

    [Test]
    public async Task ACancelledTokenCancelsEveryAsyncOperationBeforeAnyIo()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        using var cancellation = new CancellationTokenSource();
        var id = OrderId.From(Id);

        await cancellation.CancelAsync();
        session.Add(SessionScenario.NewOrder(Guid.NewGuid()));

        await Assert
            .That(async () => await session.GetAsync<Order, OrderId>(id, cancellation.Token))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await session.FlushAsync(cancellation.Token))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await session.BeginTransactionAsync(cancellation.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(scenario.Database.Events).IsEqualTo("");

        // The cancelled flush wrote nothing, so the added entity is still pending.
        await session.FlushAsync();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ACancelledTokenCancelsAnIdentityMapHitToo()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        using var cancellation = new CancellationTokenSource();

        session.Add(SessionScenario.NewOrder(Id));
        await cancellation.CancelAsync();

        await Assert
            .That(async () =>
                await session.GetAsync<Order, OrderId>(OrderId.From(Id), cancellation.Token)
            )
            .Throws<OperationCanceledException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedFlushRollsBackItsImplicitTransactionAndARetryWritesEverythingOnce(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var secondId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(SessionScenario.NewOrder(secondId));
        scenario.Database.FailsCommand(successes: 1);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(0);

        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback,begin,commit");
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Persisted[0].ParameterText).StartsWith($"Guid:{Id} ");
        await Assert
            .That(scenario.Database.Persisted[1].ParameterText)
            .StartsWith($"Guid:{secondId} ");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CommitFlushesInsideTheTransaction(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        await using (var transaction = await session.Begin(api))
        {
            session.Add(SessionScenario.NewOrder(Id));
            await transaction.Commit(api);
        }

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands[0].Sql).IsEqualTo(InsertOrder);
        await Assert.That(scenario.Database.Commands[0].InTransaction).IsTrue();
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(1);

        // The explicit transaction ended, so the next flush opens its own.
        session.Add(SessionScenario.NewOrder(Guid.NewGuid()));
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit,begin,commit");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedFlushMakesTheExplicitTransactionRollbackOnly(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(SessionScenario.NewOrder(Guid.NewGuid()));
        scenario.Database.FailsCommand(successes: 1);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");

        await transaction.Rollback(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnExplicitRollbackDiscardsTheSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        await transaction.Rollback(api);
        await transaction.Close(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
        await Assert.That(() => transaction.Commit()).Throws<ObjectDisposedException>();
        await AssertDiscarded(session, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposingATransactionWithoutCommitRollsItBackAndDiscardsTheSession(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        // A successful flush inside it does not save the session: the rollback undoes its writes.
        session.Add(SessionScenario.NewOrder(Id));
        await session.Flush(api);
        await transaction.Close(api);
        await transaction.Close(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(0);
        await AssertDiscarded(session, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedRollbackKeepsTheOriginalExceptionAndDiscardsTheSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        session.Add(SessionScenario.NewOrder(Guid.NewGuid()));
        scenario.Database.FailsCommand(successes: 1);
        scenario.Database.FailsRollback();

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected failure for: INSERT");

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback-failed");
        await AssertDiscarded(session, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedImplicitCommitDiscardsTheSessionInsteadOfRetrying(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        scenario.Database.FailsCommit();

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected commit failure");

        await AssertDiscarded(session, api);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedExplicitCommitDiscardsTheSession(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        session.Add(SessionScenario.NewOrder(Id));
        scenario.Database.FailsCommit();

        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected commit failure");

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await AssertDiscarded(session, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposingTheSessionReleasesTheConnectionEvenWhenTheTransactionDisposeThrows(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        var session = scenario.Factory.OpenSession();

        _ = await session.Begin(api);
        scenario.Database.FailsTransactionDispose();

        // The rollback succeeded, so the outcome is decided and the dispose failure is swallowed.
        await session.Close(api);

        await Assert
            .That(scenario.Database.Events)
            .IsEqualTo("open,begin,rollback,dispose-failed,close");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACommittedTransactionWhoseDisposeThrowsDoesNotLookFailed(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        await using (var transaction = await session.Begin(api))
        {
            session.Add(SessionScenario.NewOrder(Id));
            await transaction.Commit(api);
            scenario.Database.FailsTransactionDispose();
        }

        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit,dispose-failed");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ACancelledTokenDoesNotSkipTheRollback()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        using var cancellation = new CancellationTokenSource();
        var transaction = await session.BeginTransactionAsync();

        await cancellation.CancelAsync();
        await transaction.RollbackAsync(cancellation.Token);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,rollback");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedDisposeAfterASuccessfulImplicitCommitStillAcceptsTheWrites(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        scenario.Database.FailsTransactionDispose();

        await session.Flush(api);
        await session.Flush(api);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit,dispose-failed");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Persisted).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedDisposeAfterAFailedImplicitCommitKeepsTheCommitException(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(Id));
        scenario.Database.FailsCommit();
        scenario.Database.FailsTransactionDispose();

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected commit failure");

        await Assert
            .That(scenario.Database.Events)
            .IsEqualTo("open,begin,commit-failed,dispose-failed");
        await AssertDiscarded(session, api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedDisposeAfterAFailedRollbackKeepsTheRollbackException(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var transaction = await session.Begin(api);

        scenario.Database.FailsRollback();
        scenario.Database.FailsTransactionDispose();

        await Assert
            .That(async () => await transaction.Close(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Injected rollback failure");

        await Assert
            .That(scenario.Database.Events)
            .IsEqualTo("open,begin,rollback-failed,dispose-failed");
        await AssertDiscarded(session, api);
    }

    private static async Task AssertDiscarded(ISession session, SessionApi api)
    {
        await Assert
            .That(async () => await session.Get<Order, OrderId>(api, OrderId.From(Id)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

        await Assert
            .That(() => session.Add(SessionScenario.NewOrder(Guid.NewGuid())))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");

        await Assert
            .That(async () => await session.Begin(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }
}
