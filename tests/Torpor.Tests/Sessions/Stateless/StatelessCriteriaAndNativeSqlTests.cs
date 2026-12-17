using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.ReadOnly;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// Criteria and native SQL reads on a stateless session (ADR-0033, Decisions 1 and 5): criteria
/// clauses, locks, read-only no-ops, native SQL entity hydration with all <see cref="EntityRefresh"/>
/// options, projections, scalars, <c>PrepareSQLQuery</c> forwarding and ownership, and zero tracking.
/// </summary>
public sealed class StatelessCriteriaAndNativeSqlTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaSupportsFilteringOrderingPagingListUniqueResultAndCount(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((2, "b", 1, null), (1, "a", 2, null));
        world.ReturnsCrates((1, "a", 2, null));
        world.ReturnsNoRows("id", "title", "version", "depot_id");
        world.ReturnsCrates((1, "a", 2, null), (2, "b", 1, null));
        world.ReturnsCount(5L);

        await using var session = world.Open();
        var log = PersistenceLog.Start();

        var listed = await session
            .Query<Crate>()
            .Where(CrateColumns.Version.Ge(1))
            .OrderBy(CrateColumns.Title)
            .Skip(1)
            .Take(2)
            .List(api);

        await Assert.That(listed).Count().IsEqualTo(2);
        await Assert
            .That(world.Texts[0])
            .IsEqualTo(
                "SELECT \"id\", \"title\", \"version\", \"depot_id\" FROM \"crates\" "
                    + "WHERE \"version\" >= $1 ORDER BY \"title\" ASC LIMIT $2 OFFSET $3"
            );
        await Assert
            .That(string.Join("|", world.Binder.Calls))
            .IsEqualTo("Add<Int32>(1)|Add<Int32>(2)|Add<Int32>(1)");

        var single = await session.Query<Crate>().UniqueResult(api);
        await Assert.That(single).IsNotNull();

        var missing = await session.Query<Crate>().UniqueResult(api);
        await Assert.That(missing).IsNull();

        await Assert
            .That(async () => await session.Query<Crate>().UniqueResult(api))
            .Throws<NonUniqueResultException>();

        var count = await session.Query<Crate>().Where(CrateColumns.Version.Gt(0)).Count(api);
        await Assert.That(count).IsEqualTo(5L);
        await Assert.That(world.Texts[^1]).StartsWith("SELECT COUNT(*) FROM \"crates\"");
        await Assert.That(log).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaLocksRequireTransactionAreClearedByNoneAndIgnoredByCount(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        await Assert
            .That(() => session.Query<Crate>().SetLockMode(LockMode.Force))
            .Throws<ArgumentOutOfRangeException>();
        await Assert
            .That(() => session.Query<Crate>().SetLockMode((LockMode)99))
            .Throws<ArgumentOutOfRangeException>();

        // Count ignores any configured lock mode and never requires a transaction.
        world.ReturnsCount(3L);
        var lockedCount = await session.Query<Crate>().SetLockMode(LockMode.Upgrade).Count(api);
        await Assert.That(lockedCount).IsEqualTo(3L);
        await Assert.That(world.Texts[0]).DoesNotContain("FOR UPDATE");

        // List and UniqueResult with a lock outside a transaction throw before sending SQL.
        await Assert
            .That(async () => await session.Query<Crate>().SetLockMode(LockMode.Upgrade).List(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("begin a transaction");
        await Assert
            .That(async () =>
                await session.Query<Crate>().SetLockMode(LockMode.UpgradeNoWait).UniqueResult(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("begin a transaction");

        // LockMode.None clears a previously applied lock.
        world.ReturnsNoRows("id", "title", "version", "depot_id");
        _ = await session
            .Query<Crate>()
            .SetLockMode(LockMode.Upgrade)
            .SetLockMode(LockMode.None)
            .List(api);
        await Assert.That(world.Texts[1]).DoesNotContain("FOR UPDATE");

        using var tx = await session.Begin(api);
        world.ReturnsCrates((1, "locked", 1, null));
        var rows = await session.Query<Crate>().SetLockMode(LockMode.UpgradeNoKey).List(api);

        await Assert.That(rows).Count().IsEqualTo(1);
        await Assert.That(world.Texts[2]).EndsWith("FOR NO KEY UPDATE");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaSetReadOnlyIsANoOpAndProducesFreshInstances(SessionApi api)
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "ro", 1, null));
        world.ReturnsCrates((1, "rw", 2, null));

        await using var session = world.Open();
        var log = PersistenceLog.Start();

        var first = await session.Query<Crate>().SetReadOnly(true).UniqueResult(api);
        var second = await session.Query<Crate>().SetReadOnly(false).UniqueResult(api);

        await Assert.That(first!.Title).IsEqualTo("ro");
        await Assert.That(second!.Title).IsEqualTo("rw");
        await Assert.That(second).IsNotSameReferenceAs(first);
        await Assert.That(log).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NativeSqlSupportsMappedNamesScalarsProjectionsAndExecuteUpdate(SessionApi api)
    {
        var world = new StatelessWorld();

        world.ReturnsScalar("title", "alpha", "beta");
        world.ReturnsScalar("count", 9L);
        world.ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("title", typeof(string));
            table.Rows.Add(1, "summary");
        });

        await using var session = world.Open();
        var minVersion = 2;

        var titles = await session
            .CreateSQLQuery(
                $"SELECT {CrateColumns.Title.Name} FROM {CrateColumns.Table} WHERE {CrateColumns.Version.Name} >= {minVersion}"
            )
            .List<string>(api);
        await Assert.That(titles.SequenceEqual<string?>(["alpha", "beta"])).IsTrue();
        await Assert
            .That(world.Texts[0])
            .IsEqualTo("SELECT \"title\" FROM \"crates\" WHERE \"version\" >= $1");

        var count = await session
            .CreateSQLQuery($"SELECT count(*) FROM {CrateColumns.Table}")
            .UniqueResult<long>(api);
        await Assert.That(count).IsEqualTo(9L);

        var transformer = ResultTransformer<CrateSummary>.Generated<CrateSummaryProjection>();
        var summary = await session
            .CreateSQLQuery($"SELECT id, title FROM crates")
            .SetResultTransformer(transformer)
            .UniqueResult(api);
        await Assert.That(summary).IsEqualTo(new CrateSummary(1, "summary"));

        world.Affected = 4;
        var updated = await session
            .CreateSQLQuery($"UPDATE crates SET title = {"done"} WHERE id = {1}")
            .ExecuteUpdate(api);
        await Assert.That(updated).IsEqualTo(4);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NativeSqlAddEntityHydratesUntrackedAcrossRefreshModesIncludingUnversionedVersionRefresh(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "none", 1, null));
        world.ReturnsCrates((1, "version", 2, null));
        world.ReturnsCrates((1, "full", 3, null));
        world.ReturnsMarkers(7);

        await using var session = world.Open();
        var log = PersistenceLog.Start();

        var none = await session
            .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
            .SetReadOnly(true)
            .AddEntity<Crate>(EntityRefresh.None)
            .UniqueResult(api);

        var version = await session
            .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
            .AddEntity<Crate>(EntityRefresh.Version)
            .UniqueResult(api);

        var full = await session
            .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
            .AddEntity<Crate>(EntityRefresh.Full)
            .UniqueResult(api);

        // Stateless hydrates fresh instances regardless of refresh mode, so EntityRefresh.Version on an unversioned entity does not fail.
        var marker = await session
            .CreateSQLQuery($"SELECT id FROM markers")
            .AddEntity<Marker>(EntityRefresh.Version)
            .UniqueResult(api);

        await Assert.That(none!.Title).IsEqualTo("none");
        await Assert.That(version!.Title).IsEqualTo("version");
        await Assert.That(full!.Title).IsEqualTo("full");
        await Assert.That(version).IsNotSameReferenceAs(none);
        await Assert.That(full).IsNotSameReferenceAs(version);
        await Assert.That(marker!.Id).IsEqualTo(7);
        await Assert.That(log).IsEmpty();

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT 1").AddEntity<Crate>((EntityRefresh)99))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task NativeSqlHandlerRejectsForeignSessionAndForwardsThroughDecorator()
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "decorated", 1, null));

        await using var inner = world.Open();
        await using var otherStateless = world.Open();
        using var stateful = world.Factory.OpenSession();

        var decorator = new DecoratingStatelessSession(inner);

        var fromDecorator = decorator
            .CreateSQLQuery(
                $"SELECT {CrateColumns.All()} FROM {CrateColumns.Table} WHERE {CrateColumns.Id.Name} = {1}"
            )
            .AddEntity<Crate>()
            .UniqueResult();

        await Assert.That(fromDecorator!.Title).IsEqualTo("decorated");
        await Assert.That(world.Texts).Count().IsEqualTo(1);

        var crossStatelessFailure = ConsumeCrossSession(inner, otherStateless);
        await Assert.That(crossStatelessFailure).IsNotNull();
        await Assert.That(crossStatelessFailure!.Message).Contains("another session");

        var crossStatefulFailure = ConsumeCrossSession(inner, stateful);
        await Assert.That(crossStatefulFailure).IsNotNull();
        await Assert.That(crossStatefulFailure!.Message).Contains("another session");
    }

    private static InvalidOperationException? ConsumeCrossSession(
        IStatelessSession consumer,
        IStatelessSession owner
    )
    {
        var handler = new SqlQueryHandler(8, 0, owner);

        try
        {
            _ = consumer.CreateSQLQuery(ref handler);

            return null;
        }
        catch (InvalidOperationException failure)
        {
            return failure;
        }
    }

    private static InvalidOperationException? ConsumeCrossSession(
        IStatelessSession consumer,
        ISession owner
    )
    {
        var handler = new SqlQueryHandler(8, 0, owner);

        try
        {
            _ = consumer.CreateSQLQuery(ref handler);

            return null;
        }
        catch (InvalidOperationException failure)
        {
            return failure;
        }
    }

    [Test]
    public async Task ReadsNeverSendUnexpectedFlushCommandsWhenInterleavedWithWrites()
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((2, "read", 1, null));
        world.ReturnsCrates((1, "inserted", 0, null));
        world.ReturnsScalar("id", 1);

        await using var session = world.Open();

        session.Insert(new Crate(1, "inserted"));
        _ = session.Get<Crate, int>(2);
        _ = session.Query<Crate>().List();
        _ = session.CreateSQLQuery($"SELECT id FROM crates").List<int>();

        await Assert
            .That(
                world.Texts.SequenceEqual([
                    "INSERT INTO \"crates\" (\"id\", \"title\", \"version\", \"depot_id\") VALUES ($1, $2, $3, $4)",
                    "SELECT \"id\", \"title\", \"version\", \"depot_id\" FROM \"crates\" WHERE \"id\" = $1",
                    "SELECT \"id\", \"title\", \"version\", \"depot_id\" FROM \"crates\"",
                    "SELECT id FROM crates",
                ])
            )
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultMatchesUntrackedRowsByIdentifierWhileListReturnsDistinctInstances(
        SessionApi api
    )
    {
        var world = new StatelessWorld();

        world.ReturnsCrates((1, "first-row", 1, null), (1, "second-row", 1, null));
        world.ReturnsCrates((1, "first-listed", 1, null), (1, "second-listed", 1, null));
        world.ReturnsCrates((1, "criteria-first", 1, null), (1, "criteria-second", 1, null));
        world.ReturnsCrates((1, "first", 1, null), (2, "second", 1, null));

        await using var session = world.Open();

        var nativeUnique = await session
            .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
            .AddEntity<Crate>()
            .UniqueResult(api);

        await Assert.That(nativeUnique).IsNotNull();
        await Assert.That(nativeUnique!.Id).IsEqualTo(1);
        await Assert.That(nativeUnique.Title).IsEqualTo("first-row");

        var nativeListed = await session
            .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
            .AddEntity<Crate>()
            .List(api);

        await Assert.That(nativeListed).Count().IsEqualTo(2);
        await Assert.That(nativeListed[0].Id).IsEqualTo(1);
        await Assert.That(nativeListed[1].Id).IsEqualTo(1);
        await Assert.That(nativeListed[1]).IsNotSameReferenceAs(nativeListed[0]);

        var criteriaUnique = await session.Query<Crate>().UniqueResult(api);

        await Assert.That(criteriaUnique).IsNotNull();
        await Assert.That(criteriaUnique!.Id).IsEqualTo(1);
        await Assert.That(criteriaUnique.Title).IsEqualTo("criteria-first");

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT id, title, version, depot_id FROM crates")
                    .AddEntity<Crate>()
                    .UniqueResult(api)
            )
            .Throws<NonUniqueResultException>();
    }

    [Test]
    public async Task AddEntityForUnmappedEntityDisposesPreparedCommand()
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT 1").AddEntity<UnmappedEntity>())
            .Throws<InvalidOperationException>();

        await Assert.That(world.Driver.CommandsDisposed).IsEqualTo(1);
        await Assert.That(world.Texts).IsEmpty();
    }

    private sealed class UnmappedEntity;

    private sealed class DecoratingStatelessSession(IStatelessSession inner) : IStatelessSession
    {
        public SessionState State => inner.State;

        public TenantIdentifier? TenantIdentifier => inner.TenantIdentifier;

        public TEntity? Get<TEntity, TId>(TId id)
            where TEntity : class
            where TId : notnull, IEquatable<TId> => inner.Get<TEntity, TId>(id);

        public ValueTask<TEntity?> GetAsync<TEntity, TId>(
            TId id,
            System.Threading.CancellationToken cancellationToken = default
        )
            where TEntity : class
            where TId : notnull, IEquatable<TId> =>
            inner.GetAsync<TEntity, TId>(id, cancellationToken);

        public TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)
            where TEntity : class
            where TId : notnull, IEquatable<TId> => inner.Get<TEntity, TId>(id, lockMode);

        public ValueTask<TEntity?> GetAsync<TEntity, TId>(
            TId id,
            LockMode lockMode,
            System.Threading.CancellationToken cancellationToken = default
        )
            where TEntity : class
            where TId : notnull, IEquatable<TId> =>
            inner.GetAsync<TEntity, TId>(id, lockMode, cancellationToken);

        public void Refresh<TEntity>(TEntity entity)
            where TEntity : class => inner.Refresh(entity);

        public ValueTask RefreshAsync<TEntity>(
            TEntity entity,
            System.Threading.CancellationToken cancellationToken = default
        )
            where TEntity : class => inner.RefreshAsync(entity, cancellationToken);

        public void Refresh<TEntity>(TEntity entity, LockMode lockMode)
            where TEntity : class => inner.Refresh(entity, lockMode);

        public ValueTask RefreshAsync<TEntity>(
            TEntity entity,
            LockMode lockMode,
            System.Threading.CancellationToken cancellationToken = default
        )
            where TEntity : class => inner.RefreshAsync(entity, lockMode, cancellationToken);

        public void Insert<TEntity>(TEntity entity)
            where TEntity : class => inner.Insert(entity);

        public ValueTask InsertAsync<TEntity>(
            TEntity entity,
            System.Threading.CancellationToken cancellationToken = default
        )
            where TEntity : class => inner.InsertAsync(entity, cancellationToken);

        public void Update<TEntity>(TEntity entity)
            where TEntity : class => inner.Update(entity);

        public ValueTask UpdateAsync<TEntity>(
            TEntity entity,
            System.Threading.CancellationToken cancellationToken = default
        )
            where TEntity : class => inner.UpdateAsync(entity, cancellationToken);

        public void Delete<TEntity>(TEntity entity)
            where TEntity : class => inner.Delete(entity);

        public ValueTask DeleteAsync<TEntity>(
            TEntity entity,
            System.Threading.CancellationToken cancellationToken = default
        )
            where TEntity : class => inner.DeleteAsync(entity, cancellationToken);

        public void InsertMultiple<TEntity>(IReadOnlyCollection<TEntity> entities)
            where TEntity : class => inner.InsertMultiple(entities);

        public ValueTask InsertMultipleAsync<TEntity>(
            IReadOnlyCollection<TEntity> entities,
            System.Threading.CancellationToken cancellationToken = default
        )
            where TEntity : class => inner.InsertMultipleAsync(entities, cancellationToken);

        public void UpdateMultiple<TEntity>(IReadOnlyCollection<TEntity> entities)
            where TEntity : class => inner.UpdateMultiple(entities);

        public ValueTask UpdateMultipleAsync<TEntity>(
            IReadOnlyCollection<TEntity> entities,
            System.Threading.CancellationToken cancellationToken = default
        )
            where TEntity : class => inner.UpdateMultipleAsync(entities, cancellationToken);

        public void DeleteMultiple<TEntity>(IReadOnlyCollection<TEntity> entities)
            where TEntity : class => inner.DeleteMultiple(entities);

        public ValueTask DeleteMultipleAsync<TEntity>(
            IReadOnlyCollection<TEntity> entities,
            System.Threading.CancellationToken cancellationToken = default
        )
            where TEntity : class => inner.DeleteMultipleAsync(entities, cancellationToken);

        public ICriteria<TEntity> Query<TEntity>()
            where TEntity : class => inner.Query<TEntity>();

        public ISQLQuery CreateSQLQuery(
            [System.Runtime.CompilerServices.InterpolatedStringHandlerArgument("")]
                ref SqlQueryHandler sql
        ) => inner.CreateSQLQuery(ref sql);

        public PreparedSqlQuery PrepareSQLQuery() => inner.PrepareSQLQuery();

        public ISessionTransaction BeginTransaction() => inner.BeginTransaction();

        public ValueTask<ISessionTransaction> BeginTransactionAsync(
            System.Threading.CancellationToken cancellationToken = default
        ) => inner.BeginTransactionAsync(cancellationToken);

        public void Dispose() => inner.Dispose();

        public ValueTask DisposeAsync() => inner.DisposeAsync();
    }
}
