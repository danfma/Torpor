using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Transactions;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.ReadOnly;
using Torpor.Tests.Sessions.TenancyFixtures;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// Multi-tenancy isolation and ADR-0033 Decision 3 failure table for stateless reads (<c>Get</c>,
/// <c>Refresh</c>, criteria queries with reference fetch, and native SQL): tenant predicates and
/// row verification, explicit global scope rules, outside/own-tx/supplied-tx failures, async usage
/// error immediacy, cancellation, binder errors, and <c>OpenReaderGuard</c>.
/// </summary>
public sealed class StatelessReadTenancyAndFailureTests
{
    private static readonly Guid Tenant = StatelessWorld.Tenant;
    private static readonly Guid Foreign = StatelessWorld.Foreign;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TenantedGetRefreshCriteriaAndReferenceFetchQualifyQueriesWithSessionTenant(
        SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true);

        world.ReturnsPallets((4, Tenant, "t1", 2));
        world.ReturnsPallets((4, Tenant, "t2", 3));
        world.ReturnsPallets((4, Tenant, "t2", 3));
        world.ReturnsTenantItems((10, Tenant, 1));
        world.ReturnsTenantBaskets((1, Tenant, null));

        await using var session = world.Open();

        var pallet = await session.Get<Pallet, int>(api, 4);
        await Assert.That(pallet!.Title).IsEqualTo("t1");
        await Assert.That(world.Texts[0]).Contains("\"tenant_id\" = $2");
        await Assert
            .That(string.Join("|", world.Binder.Calls.TakeLast(2)))
            .IsEqualTo($"Add<Int32>(4)|Add<Guid>({Tenant})");

        await session.Refresh(api, pallet);
        await Assert.That(pallet.Title).IsEqualTo("t2");
        await Assert.That(pallet.Version).IsEqualTo(3);

        var queried = await session.Query<Pallet>().Where(PalletColumns.Version.Eq(3)).List(api);
        await Assert.That(queried).Count().IsEqualTo(1);
        await Assert.That(world.Texts[2]).Contains("\"tenant_id\" = $2");

        var items = await session
            .Query<TenantItem>()
            .Fetch(TenantItemAssociations.Basket)
            .List(api);
        await Assert.That(items).Count().IsEqualTo(1);
        await Assert.That(items[0].Basket.IsLoaded).IsTrue();
        await Assert.That(items[0].Basket.Target.Id).IsEqualTo(1);
        await Assert.That(world.Texts[4]).Contains("\"tenant_id\" = $2");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DanglingReferenceFetchAndForeignRefreshNameOrHideByTenant(SessionApi api)
    {
        var world = new StatelessWorld(tenanted: true);

        world.ReturnsTenantItems((10, Tenant, 99));
        world.ReturnsNoRows("id", "tenant_id", "lookup_id");
        world.ReturnsNoRows("id", "tenant_id", "title", "version");

        await using var session = world.Open();

        var missingRef = await Assert
            .That(async () =>
                await session.Query<TenantItem>().Fetch(TenantItemAssociations.Basket).List(api)
            )
            .Throws<ObjectNotFoundException>();
        await Assert.That(missingRef!.Message).Contains(Tenant.ToString());

        var refreshMissing = await Assert
            .That(async () => await session.Refresh(api, new Pallet(4, "p")))
            .Throws<ObjectNotFoundException>();
        await Assert.That(refreshMissing!.Message).Contains("cannot be refreshed");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NativeSqlEntityReadVerifiesTenantRowAndRefusesForeignRows(SessionApi api)
    {
        var world = new StatelessWorld(tenanted: true);

        world.ReturnsPallets((4, Foreign, "leaked", 1));

        await using var session = world.Open();

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT id, tenant_id, title, version FROM pallets")
                    .AddEntity<Pallet>()
                    .List(api)
            )
            .Throws<TenantMismatchException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ExplicitGlobalSessionRefusesTenantedReadsBeforeSqlWhileAllowingGlobalEntities(
        SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true);
        await using var global = world.OpenGlobal();

        await Assert
            .That(async () => await global.Get<Pallet, int>(api, 1))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("explicit global session");

        await Assert
            .That(async () => await global.Refresh(api, new Pallet(1, "p")))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("explicit global session");

        await Assert
            .That(() => global.Query<Pallet>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("explicit global session");

        await Assert
            .That(() => global.CreateSQLQuery($"SELECT 1").AddEntity<Pallet>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("explicit global session");

        await Assert.That(world.Driver.CommandsDisposed).IsEqualTo(1);
        await Assert.That(world.Texts).IsEmpty();

        world.ReturnsGlobalLookups((1, "global"));
        var lookup = await global.Get<GlobalLookup, int>(api, 1);
        await Assert.That(lookup!.Name).IsEqualTo("global");
    }

    [Test]
    [MatrixDataSource]
    public async Task DriverFailureOnReadsFollowsDecision3AcrossAllTransactionPlaces(
        [Matrix(
            StatelessFailureTests.Place.Outside,
            StatelessFailureTests.Place.OwnTransaction,
            StatelessFailureTests.Place.Supplied
        )]
            StatelessFailureTests.Place place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(ReadKind.Get, ReadKind.Refresh, ReadKind.Criteria, ReadKind.NativeSql)]
            ReadKind read
    )
    {
        var world = new StatelessWorld();
        await using var scene = await ReadScene.Open(world, place, api);

        world.Driver.ExecuteFailure = StatelessWorld.Unknown;

        await Assert
            .That(async () => await RunRead(scene.Session, api, read))
            .Throws<TimeoutException>();

        world.Driver.ExecuteFailure = null;

        switch (place)
        {
            case StatelessFailureTests.Place.Outside:
                await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
                world.ReturnsCrates((1, "recovered", 1, null));
                var crate = await scene.Session.Get<Crate, int>(api, 1);
                await Assert.That(crate!.Title).IsEqualTo("recovered");

                break;

            case StatelessFailureTests.Place.OwnTransaction:
                await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
                await Assert
                    .That(async () => await scene.Transaction!.Commit(api))
                    .Throws<InvalidOperationException>()
                    .WithMessageContaining("rollback-only");
                await scene.Transaction!.Rollback(api);

                world.ReturnsCrates((1, "after-rollback", 1, null));
                var recovered = await scene.Session.Get<Crate, int>(api, 1);
                await Assert.That(recovered!.Title).IsEqualTo("after-rollback");

                break;

            case StatelessFailureTests.Place.Supplied:
                await Assert.That(scene.Session.State).IsEqualTo(SessionState.Faulted);
                await Assert.That(world.Driver.Rollbacks).IsEqualTo(0);

                break;
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NonDriverReadErrorsLeaveOwnTransactionCommittableAndSessionOpen(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        await using var tx = await session.Begin(api);

        world.ReturnsNoRows("id", "title", "version", "depot_id");

        await Assert
            .That(async () => await session.Refresh(api, new Crate(1, "missing")))
            .Throws<ObjectNotFoundException>();

        world.ReturnsCrates((1, "c", 1, 999));
        world.ReturnsNoRows("id", "name");

        await Assert
            .That(async () => await session.Query<Crate>().Fetch(CrateAssociations.Depot).List(api))
            .Throws<ObjectNotFoundException>();

        await tx.Commit(api);
        await Assert.That(world.Driver.Commits).IsEqualTo(1);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    public async Task AsyncUsageErrorsThrowSynchronouslyAndPreCancelledTokensSendNothing()
    {
        var world = new StatelessWorld();
        world.Driver.IgnoresCancellation = true;

        await using var session = world.Open();
        await using var tx = await session.BeginTransactionAsync();

        await Assert
            .That(() =>
            {
                _ = session.GetAsync<Crate, int>(1, LockMode.Force).AsTask();
            })
            .Throws<InvalidOperationException>();

        await Assert
            .That(() =>
            {
                _ = session.GetAsync<Crate, int>(1, (LockMode)99).AsTask();
            })
            .Throws<ArgumentOutOfRangeException>();

        await Assert
            .That(() =>
            {
                _ = session.RefreshAsync<Crate>(null!).AsTask();
            })
            .Throws<ArgumentNullException>();

        await Assert
            .That(() =>
            {
                _ = session.Query<Crate>().SetLockMode(LockMode.Upgrade);
                _ = session.Query<Crate>().SetLockMode(LockMode.Force);
            })
            .Throws<ArgumentOutOfRangeException>();

        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert
            .That(async () => await session.GetAsync<Crate, int>(1, cancelled.Token))
            .Throws<OperationCanceledException>();
        await Assert
            .That(async () => await session.RefreshAsync(new Crate(1, "c"), cancelled.Token))
            .Throws<OperationCanceledException>();
        await Assert
            .That(async () => await session.Query<Crate>().ListAsync(cancelled.Token))
            .Throws<OperationCanceledException>();
        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
                    .AddEntity<Crate>()
                    .ListAsync(cancelled.Token)
            )
            .Throws<OperationCanceledException>();

        await Assert.That(world.Texts).IsEmpty();
        await tx.CommitAsync();
        await Assert.That(world.Driver.Commits).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ClientSideBinderFailureBeforeSendSendsNothingAndLeavesTransactionCommittable(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        await using var tx = await session.Begin(api);

        world.Binder.FailsNext = true;
        await Assert
            .That(async () => await session.Get<Crate, int>(api, 1))
            .Throws<FormatException>();

        world.Binder.FailsNext = true;
        await Assert
            .That(async () => await session.Refresh(api, new Crate(1, "c")))
            .Throws<FormatException>();

        world.Binder.FailsNext = true;
        await Assert
            .That(async () => await session.Query<Crate>().Where(CrateColumns.Id.Eq(1)).List(api))
            .Throws<FormatException>();

        world.Binder.FailsNext = true;

        if (api == SessionApi.Sync)
        {
            await Assert
                .That(() => session.Query<Crate>().Where(CrateColumns.Id.Eq(1)).Count())
                .Throws<FormatException>();
        }
        else
        {
            var countTask = session.Query<Crate>().Where(CrateColumns.Id.Eq(1)).CountAsync();

            await Assert.That(async () => await countTask).Throws<FormatException>();
        }

        await Assert.That(world.Texts).IsEmpty();
        await tx.Commit(api);
        await Assert.That(world.Driver.Commits).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ReentrantReadOrWriteDuringHydrationOrBindingIsRefusedByOpenReaderGuard(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        InvalidOperationException? hydrationRefusal = null;

        world.ReturnsCrates((1, "row", 1, null));
        world.OnRowRead = () =>
        {
            try
            {
                _ = session.Get<Crate, int>(2);
            }
            catch (InvalidOperationException refused)
            {
                hydrationRefusal = refused;
            }
        };

        var crate = await session.Get<Crate, int>(api, 1);

        await Assert.That(crate!.Title).IsEqualTo("row");
        await Assert.That(hydrationRefusal?.Message).Contains("still executing");

        InvalidOperationException? bindingRefusal = null;

        world.Binder.WhileBinding = () =>
        {
            try
            {
                session.Insert(new Marker(9));
            }
            catch (InvalidOperationException refused)
            {
                bindingRefusal = refused;
            }
        };
        world.ReturnsCrates((1, "second", 1, null));

        var second = await session.Get<Crate, int>(api, 1);

        await Assert.That(second!.Title).IsEqualTo("second");
        await Assert.That(bindingRefusal?.Message).Contains("still executing");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TenantedMultiKeyFetchBindsTenantParameterOnAnyQuery(SessionApi api)
    {
        var world = new StatelessWorld(tenanted: true);

        world.ReturnsTenantItems((10, Tenant, 1), (11, Tenant, 2));
        world.ReturnsTenantBaskets((1, Tenant, null), (2, Tenant, null));

        await using var session = world.Open();

        var items = await session
            .Query<TenantItem>()
            .Fetch(TenantItemAssociations.Basket)
            .List(api);

        await Assert.That(items).Count().IsEqualTo(2);
        await Assert.That(items[0].Basket.Target.Id).IsEqualTo(1);
        await Assert.That(items[1].Basket.Target.Id).IsEqualTo(2);
        await Assert.That(world.Texts[1]).Contains("= ANY($1) AND \"tenant_id\" = $2");
        await Assert
            .That(string.Join("|", world.Binder.Calls.TakeLast(2)))
            .IsEqualTo($"AddArray<Int32>(1,2)|Add<Guid>({Tenant})");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ForeignTenantRowIsRejectedAcrossGetRefreshCriteriaAndReferenceFetch(
        SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true);

        world.ReturnsPallets((4, Foreign, "leaked-get", 1));
        world.ReturnsPallets((4, Foreign, "leaked-refresh", 99));
        world.ReturnsPallets((4, Foreign, "leaked-list", 1));
        world.ReturnsPallets((4, Foreign, "leaked-unique", 1));
        world.ReturnsTenantItems((10, Tenant, 1));
        world.ReturnsTenantBaskets((1, Foreign, null));

        await using var session = world.Open();

        await Assert
            .That(async () => await session.Get<Pallet, int>(api, 4))
            .Throws<TenantMismatchException>();

        var pallet = new Pallet(4, "kept") { Tenant = Tenant, Version = 7 };

        await Assert
            .That(async () => await session.Refresh(api, pallet))
            .Throws<TenantMismatchException>();

        await Assert.That(pallet.Title).IsEqualTo("kept");
        await Assert.That(pallet.Version).IsEqualTo(7);
        await Assert.That(pallet.Tenant).IsEqualTo(Tenant);

        await Assert
            .That(async () => await session.Query<Pallet>().List(api))
            .Throws<TenantMismatchException>();

        await Assert
            .That(async () => await session.Query<Pallet>().UniqueResult(api))
            .Throws<TenantMismatchException>();

        await Assert
            .That(async () =>
                await session.Query<TenantItem>().Fetch(TenantItemAssociations.Basket).List(api)
            )
            .Throws<TenantMismatchException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task DisposedOrFaultedSessionRefusesAllReadEntryPointsAndPreparedQueriesSynchronously(
        [Matrix(false, true)] bool faulted,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld();
        var session = world.Open();

        var preparedCriteria = session.Query<Crate>();
        var preparedNativeList = session
            .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
            .AddEntity<Crate>();
        var preparedNativeUnique = session
            .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
            .AddEntity<Crate>();
        var preparedScalar = session.CreateSQLQuery($"SELECT 1");

        if (faulted)
        {
            world.Driver.ExecuteFailure = StatelessWorld.Unknown;

            try
            {
                await session.Insert(api, new Marker(1));
            }
            catch (TimeoutException)
            {
                // Faulted session ready for checks below.
            }

            world.Driver.ExecuteFailure = null;
            await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
        }
        else if (api == SessionApi.Sync)
        {
            session.Dispose();
        }
        else
        {
            await session.DisposeAsync();
        }

        var textsBefore = world.Texts.Count;

        try
        {
            if (api == SessionApi.Sync)
            {
                await AssertUnusable(faulted, () => _ = session.Get<Crate, int>(1));
                await AssertUnusable(faulted, () =>
                    _ = session.Get<Crate, int>(1, LockMode.Upgrade)
                );
                await AssertUnusable(faulted, () => session.Refresh(new Crate(1, "c")));
                await AssertUnusable(faulted, () =>
                    session.Refresh(new Crate(1, "c"), LockMode.Upgrade)
                );
                await AssertUnusable(faulted, () => _ = session.Query<Crate>());
                await AssertUnusable(faulted, () => _ = session.CreateSQLQuery($"SELECT 1"));
                await AssertUnusable(faulted, () => _ = session.PrepareSQLQuery());
                await AssertUnusable(faulted, () => _ = preparedCriteria.List());
                await AssertUnusable(faulted, () => _ = preparedCriteria.UniqueResult());
                await AssertUnusable(faulted, () => _ = preparedCriteria.Count());
                await AssertUnusable(faulted, () => _ = preparedNativeList.List());
                await AssertUnusable(faulted, () => _ = preparedNativeUnique.UniqueResult());
                await AssertUnusable(faulted, () => _ = preparedScalar.List<int>());
            }
            else
            {
                await AssertUnusable(faulted, () => _ = session.GetAsync<Crate, int>(1).AsTask());
                await AssertUnusable(faulted, () =>
                    _ = session.GetAsync<Crate, int>(1, LockMode.Upgrade).AsTask()
                );
                await AssertUnusable(faulted, () =>
                    _ = session.RefreshAsync(new Crate(1, "c")).AsTask()
                );
                await AssertUnusable(faulted, () =>
                    _ = session.RefreshAsync(new Crate(1, "c"), LockMode.Upgrade).AsTask()
                );
                await AssertUnusable(faulted, () => _ = session.Query<Crate>());
                await AssertUnusable(faulted, () => _ = session.CreateSQLQuery($"SELECT 1"));
                await AssertUnusable(faulted, () => _ = session.PrepareSQLQuery());
                await AssertUnusable(faulted, () => _ = preparedCriteria.ListAsync().AsTask());
                await AssertUnusable(faulted, () =>
                    _ = preparedCriteria.UniqueResultAsync().AsTask()
                );
                await AssertUnusable(faulted, () => _ = preparedCriteria.CountAsync().AsTask());
                await AssertUnusable(faulted, () => _ = preparedNativeList.ListAsync().AsTask());
                await AssertUnusable(faulted, () =>
                    _ = preparedNativeUnique.UniqueResultAsync().AsTask()
                );
                await AssertUnusable(faulted, () => _ = preparedScalar.ListAsync<int>().AsTask());
            }

            await Assert.That(world.Texts).Count().IsEqualTo(textsBefore);
        }
        finally
        {
            await session.DisposeAsync();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task QueryRunDisposesCommandWhenOriginGuardRefusesOrFlushingOriginIsMissing(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var origin = (IQueryOrigin)session;
        var guardedCommand = origin.Connection.CreateCommand();

        origin.Connection.Guard.Enter();

        try
        {
            await Assert
                .That(async () =>
                {
                    if (api == SessionApi.Sync)
                    {
                        QueryRun.Run<int, AffectedRows>(
                            origin,
                            guardedCommand,
                            default,
                            StatementKind.Command
                        );
                    }
                    else
                    {
                        await QueryRun.RunAsync<int, AffectedRows>(
                            origin,
                            guardedCommand,
                            default,
                            StatementKind.Command,
                            CancellationToken.None
                        );
                    }
                })
                .Throws<InvalidOperationException>()
                .WithMessageContaining("still executing");
        }
        finally
        {
            origin.Connection.Guard.Exit();
        }

        await Assert.That(world.Driver.CommandsDisposed).IsEqualTo(1);

        var invalidOrigin = new MissingFlushingOrigin(origin.Connection, origin.Transactions);
        var unflushableCommand = invalidOrigin.Connection.CreateCommand();

        await Assert
            .That(async () =>
            {
                if (api == SessionApi.Sync)
                {
                    QueryRun.Run<int, AffectedRows>(
                        invalidOrigin,
                        unflushableCommand,
                        default,
                        StatementKind.Command
                    );
                }
                else
                {
                    await QueryRun.RunAsync<int, AffectedRows>(
                        invalidOrigin,
                        unflushableCommand,
                        default,
                        StatementKind.Command,
                        CancellationToken.None
                    );
                }
            })
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(IFlushingQueryOrigin));

        await Assert.That(world.Driver.CommandsDisposed).IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    public async Task MidHydrationConverterFailureClosesReaderAndDisposesCommandAndKeepsSessionOpen(
        SessionApi api,
        bool criteria
    )
    {
        var world = new StatelessWorld();

        world.ReturnsTallies((1, "first", "OK", 1, null), (2, "second", "BAD", 1, null));

        await using var session = world.Open();

        await Assert
            .That(async () =>
            {
                if (criteria)
                {
                    _ = await session.Query<Tally>().List(api);
                }
                else
                {
                    _ = await session
                        .CreateSQLQuery($"SELECT id, title, code, version, depot_id FROM tallies")
                        .AddEntity<Tally>()
                        .List(api);
                }
            })
            .Throws<FormatException>();

        await Assert.That(world.Driver.CommandsDisposed).IsEqualTo(1);
        await Assert.That(world.Driver.Events).EndsWith(",close");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        world.ReturnsTallies((3, "recovered", "OK", 1, null));
        var recovered = await session.Query<Tally>().List(api);

        await Assert.That(recovered).Count().IsEqualTo(1);
        await Assert.That(recovered[0].Title).IsEqualTo("recovered");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task MidReadCancellationClosesReaderAndDisposesCommandAndKeepsSessionOpen(
        bool criteria
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "first", 1, null), (2, "second", 1, null));

        using var cancellation = new CancellationTokenSource();

        world.OnRowRead = () => cancellation.Cancel();

        await using var session = world.Open();

        await Assert
            .That(async () =>
            {
                if (criteria)
                {
                    _ = await session.Query<Crate>().ListAsync(cancellation.Token);
                }
                else
                {
                    _ = await session
                        .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
                        .AddEntity<Crate>()
                        .ListAsync(cancellation.Token);
                }
            })
            .Throws<OperationCanceledException>();

        await Assert.That(world.Driver.CommandsDisposed).IsEqualTo(1);
        await Assert.That(world.Driver.Events).EndsWith(",close");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        world.ReturnsCrates((3, "after-cancel", 1, null));
        var next = await session.Query<Crate>().ListAsync();

        await Assert.That(next).Count().IsEqualTo(1);
        await Assert.That(next[0].Title).IsEqualTo("after-cancel");
    }

    private static async ValueTask AssertUnusable(bool faulted, Action call)
    {
        if (faulted)
        {
            await Assert
                .That(call)
                .Throws<InvalidOperationException>()
                .WithMessageContaining("must be discarded");
        }
        else
        {
            await Assert.That(call).Throws<ObjectDisposedException>();
        }
    }

    private sealed class MissingFlushingOrigin(
        SessionConnection connection,
        IUserTransactionSource transactions
    ) : IQueryOrigin
    {
        public SessionConnection Connection => connection;

        public IUserTransactionSource Transactions => transactions;

        public bool StagesEntities => false;

        public void ThrowIfUnusable() { }

        public QueryExecution ExecutionFor(StatementKind kind) => FlushThenExecute.Instance;
    }

    public enum ReadKind
    {
        Get,
        Refresh,
        Criteria,
        NativeSql,
    }

    private static ValueTask RunRead(IStatelessSession session, SessionApi api, ReadKind kind) =>
        kind switch
        {
            ReadKind.Get => Discard(session.Get<Crate, int>(api, 1)),
            ReadKind.Refresh => session.Refresh(api, new Crate(1, "c")),
            ReadKind.Criteria => Discard(session.Query<Crate>().List(api)),
            ReadKind.NativeSql => Discard(
                session
                    .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
                    .AddEntity<Crate>()
                    .List(api)
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown read kind."),
        };

    private static async ValueTask Discard<T>(ValueTask<T> task) => _ = await task;

    private sealed class ReadScene : IAsyncDisposable
    {
        private readonly ScriptedConnection? _connection;

        private ReadScene(
            IStatelessSession session,
            ISessionTransaction? transaction,
            ScriptedConnection? connection
        )
        {
            Session = session;
            Transaction = transaction;
            _connection = connection;
        }

        public IStatelessSession Session { get; }

        public ISessionTransaction? Transaction { get; }

        public static async ValueTask<ReadScene> Open(
            StatelessWorld world,
            StatelessFailureTests.Place place,
            SessionApi api
        )
        {
            if (place == StatelessFailureTests.Place.Supplied)
            {
                var connection = new ScriptedConnection(world.Driver);

                connection.Open();

                var transaction = connection.BeginTransaction();

                return new ReadScene(
                    world
                        .Factory.WithOptions()
                        .Connection(connection)
                        .Transaction(transaction)
                        .OpenStatelessSession(),
                    null,
                    connection
                );
            }

            var session = world.Open();

            return new ReadScene(
                session,
                place == StatelessFailureTests.Place.OwnTransaction
                    ? await session.Begin(api)
                    : null,
                null
            );
        }

        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync();
            _connection?.Dispose();
        }
    }
}
