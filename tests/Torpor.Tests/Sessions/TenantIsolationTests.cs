using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

public sealed class TenantIsolationTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Foreign = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task OwnershipIsVerifiedOncePerEntryPerFlush(bool asynchronous, bool dirty)
    {
        using var session = Open(new() { ReaderFor = _ => Row(Tenant) });
        var entity = session.Get<TenantWidget, int>(1)!;
        entity.OwnershipChecks = 0;

        if (dirty)
        {
            entity.Name = "changed";
        }

        if (asynchronous)
        {
            await session.FlushAsync();
        }
        else
        {
            session.Flush();
        }

        await Assert.That(entity.OwnershipChecks).IsEqualTo(dirty ? 2 : 1);
    }

    [Test]
    public async Task VerifiedGuidRowDoesNotRepeatEntityOwnershipCheck()
    {
        using var session = Open(new() { ReaderFor = _ => Row(Tenant) });
        var entity = session.Get<TenantWidget, int>(1)!;

        await Assert.That(entity.OwnershipChecks).IsEqualTo(0);
    }

    [Test]
    public async Task PendingWriteProbeIsPureEvenWithAlteredCleanOwnership()
    {
        var driver = new ScriptedDriver { ReaderFor = _ => Row(Tenant) };
        using var session = Open(driver);
        var entity = session.Get<TenantWidget, int>(1)!;
        entity.Tenant = Foreign;
        entity.OwnershipChecks = 0;
        var events = driver.Events;

        await Assert
            .That(((Torpor.Sessions.Flushing.IFlushTarget)session).HasPendingWrites())
            .IsFalse();

        await Assert.That(entity.OwnershipChecks).IsEqualTo(0);
        await Assert.That(driver.Events).IsEqualTo(events);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task IsolatedTenantMutationIsDirtyWithoutAdvancingFlushVerification(
        bool asynchronous
    )
    {
        var driver = new ScriptedDriver { ReaderFor = _ => Row(Tenant) };
        using var session = Open(driver);
        var entity = session.Get<TenantWidget, int>(1)!;
        var target = (Torpor.Sessions.Flushing.IFlushTarget)session;

        target.VerifyStreamOwnership();
        entity.Tenant = Foreign;

        var events = driver.Events;

        await Assert.That(target.HasPendingWrites()).IsFalse();
        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(entity.Tenant).IsEqualTo(Foreign);
        await Assert.That(driver.Events).IsEqualTo(events);

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await session.FlushAsync();
                }
                else
                {
                    session.Flush();
                }
            })
            .ThrowsExactly<TenantMismatchException>();

        await Assert.That(driver.Events).IsEqualTo(events);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task StreamPreflightRejectsAlteredCleanOwnershipBeforeIo(bool asynchronous)
    {
        var driver = new ScriptedDriver { ReaderFor = _ => Row(Tenant) };
        using var session = Open(driver);
        var entity = session.Get<TenantWidget, int>(1)!;
        var target = (Torpor.Sessions.Flushing.IFlushTarget)session;
        var execution = Torpor.Sessions.Flushing.RejectPendingThenExecute.Instance;

        target.VerifyStreamOwnership();
        entity.Tenant = Foreign;
        var events = driver.Events;

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await execution.BeforeStatementAsync(target, default);
                }
                else
                {
                    execution.BeforeStatement(target);
                }
            })
            .ThrowsExactly<TenantMismatchException>();

        await Assert.That(driver.Events).IsEqualTo(events);
    }

    [Test]
    public async Task MembershipVerificationNeverFillsAnUnadmittedEntity()
    {
        using var session = Open(new());
        var tracker = CompiledCatalog
            .Compile(Catalog(), Provider(new(), new()))
            .CreateTracker<TenantWidget, int>((ILoaderSession)session);
        var entity = new TenantWidget(7, default, "not admitted");

        await Assert
            .That(() => tracker.EnsureMembership(entity, TenantOperations.CollectionMembership))
            .ThrowsExactly<TenantMismatchException>();
        await Assert.That(entity.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(tracker.TryFind(7, ReadMode.NoPromotion, out _)).IsFalse();
    }

    [Test]
    public async Task GlobalQueryUsesTheSingleTrackerRefusal()
    {
        using var session = TenantOpeningTests.CreateFactory(new()).OpenSession(TenantScope.Global);

        await Assert
            .That(() => session.Query<TenantWidget>())
            .ThrowsExactly<InvalidOperationException>()
            .WithMessage("An explicit global session cannot access tenant-scoped entities.");
    }

    [Test]
    public async Task InsertFillsTenant()
    {
        using var session = Open(new());
        var entity = new TenantWidget(1, default, "new");

        session.Add(entity);

        await Assert.That(entity.Tenant).IsEqualTo(Tenant);
    }

    [Test]
    public async Task AddCannotRefillAlteredLoadedOwnership()
    {
        using var session = Open(new() { ReaderFor = _ => Row(Tenant) });
        var entity = session.Get<TenantWidget, int>(1)!;

        entity.Tenant = Guid.Empty;

        await Assert.That(() => session.Add(entity)).ThrowsExactly<TenantMismatchException>();
        await Assert.That(entity.Tenant).IsEqualTo(Guid.Empty);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AdmittedAddKeepsItsFillAfterAFailedFlushAndInsertRevalidatesOwnership(
        bool asynchronous
    )
    {
        // One rule (ADR-0013, Decision 4): Add fills the tenant only when it admits the entity. This
        // Add was admitted, so the fill stays whatever the flush does; a refused Add fills nothing
        // (RefusedStagedAddDoesNotFillTenant, RefusedAdmissionLeavesTheTenantUnset).
        var driver = new ScriptedDriver { FailsExecute = true };
        using var session = Open(driver);
        var entity = new TenantWidget(1, default, "new");

        session.Add(entity);

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await session.FlushAsync();
                }
                else
                {
                    session.Flush();
                }
            })
            .Throws<InvalidOperationException>();
        await Assert.That(entity.Tenant).IsEqualTo(Tenant);

        using var next = Open(new());

        next.Add(entity);
        entity.Tenant = Foreign;

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await next.FlushAsync();
                }
                else
                {
                    next.Flush();
                }
            })
            .ThrowsExactly<TenantMismatchException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TenantWritesBindSessionTenantLast(bool delete)
    {
        var binder = new RecordingBinder();
        using var session = Open(new() { ReaderFor = _ => Row(Tenant) }, binder);
        var entity = session.Get<TenantWidget, int>(1)!;

        if (delete)
        {
            session.Delete(entity);
        }
        else
        {
            entity.Name = "changed";
        }

        session.Flush();

        await Assert.That(binder.Calls[^1]).IsEqualTo($"Add<Guid>({Tenant})");
    }

    [Test]
    [Arguments(-1)]
    [Arguments(-2)]
    public async Task MissingRowCountIsRejected(int count)
    {
        using var session = Open(new() { AffectedFor = _ => count });

        session.Delete(new TenantWidget(1, Tenant, "detached"));

        await Assert
            .That(session.Flush)
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("did not report");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ForeignTenantAdmissionIsRefused(bool delete)
    {
        var driver = new ScriptedDriver();
        using var session = Open(driver);
        var entity = new TenantWidget(1, Foreign, "foreign");

        await Assert
            .That(() =>
            {
                if (delete)
                {
                    session.Delete(entity);
                }
                else
                {
                    session.Add(entity);
                }
            })
            .ThrowsExactly<TenantMismatchException>();

        await Assert.That(driver.Events).IsEqualTo("");
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task AddOfAnotherInstanceWithATrackedIdReportsTheIdentityConflict(
        bool removed,
        bool foreign
    )
    {
        using var session = Open(new() { ReaderFor = _ => Row(Tenant) });
        var tracked = session.Get<TenantWidget, int>(1)!;
        var held = foreign ? Foreign : Guid.Empty;
        var other = new TenantWidget(1, held, "another instance");

        if (removed)
        {
            session.Delete(tracked);
        }

        await Assert
            .That(() => session.Add(other))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining(removed ? "is marked for deletion" : "is already tracked");

        await Assert.That(other.Tenant).IsEqualTo(held);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DeleteOfAnotherInstanceWithATrackedIdReportsTheIdentityConflict(bool foreign)
    {
        using var session = Open(new() { ReaderFor = _ => Row(Tenant) });
        session.Get<TenantWidget, int>(1);
        var held = foreign ? Foreign : Guid.Empty;
        var other = new TenantWidget(1, held, "another instance");

        await Assert
            .That(() => session.Delete(other))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("is already tracked");

        await Assert.That(other.Tenant).IsEqualTo(held);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DetachedDeleteWithUnsetTenantDeletesOnlyItsOwnTenantRow(bool asynchronous)
    {
        var table = new TenantWidgetRows((1, Tenant), (1, Foreign), (2, Foreign));
        using var session = Open(table.Driver, table.Binder);
        var detached = new TenantWidget(1, default, "deleted by id");

        session.Delete(detached);

        // A detached Delete is an admission, like Add: the instance takes the session's tenant.
        await Assert.That(detached.Tenant).IsEqualTo(Tenant);

        if (asynchronous)
        {
            await session.FlushAsync();
        }
        else
        {
            session.Flush();
        }

        await Assert
            .That(table.Rows)
            .IsEquivalentTo([(1, Foreign), (2, Foreign)], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DetachedDeleteOfAnotherTenantIdIsStaleAndDeletesNothing(bool asynchronous)
    {
        var table = new TenantWidgetRows((1, Tenant), (2, Foreign));
        using var session = Open(table.Driver, table.Binder);

        session.Delete(new TenantWidget(2, default, "another tenant's id"));

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await session.FlushAsync();
                }
                else
                {
                    session.Flush();
                }
            })
            .ThrowsExactly<StaleObjectStateException>();

        await Assert
            .That(table.Rows)
            .IsEquivalentTo([(1, Tenant), (2, Foreign)], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false, FlushMode.Auto)]
    [Arguments(true, FlushMode.Auto)]
    [Arguments(false, FlushMode.Commit)]
    [Arguments(true, FlushMode.Commit)]
    [Arguments(false, FlushMode.Manual)]
    [Arguments(true, FlushMode.Manual)]
    public async Task GetCannotReadAnotherTenant(bool asynchronous, FlushMode mode)
    {
        var driver = new ScriptedDriver
        {
            ReaderFor = command =>
                Row(
                    command.CommandText.Contains("\"tenant_id\" = $2", StringComparison.Ordinal)
                        ? null
                        : Foreign
                ),
        };
        using var session = Open(driver);
        session.FlushMode = mode;
        var entity = asynchronous
            ? await session.GetAsync<TenantWidget, int>(1)
            : session.Get<TenantWidget, int>(1);

        await Assert.That(entity).IsNull();
    }

    [Test]
    public async Task GetBindsKeyThenSessionTenant()
    {
        var binder = new RecordingBinder();
        var driver = new ScriptedDriver { ReaderFor = _ => Row(Tenant) };
        using var session = Open(driver, binder);

        session.Get<TenantWidget, int>(1);

        await Assert
            .That(binder.Calls)
            .IsEquivalentTo(["Add<Int32>(1)", $"Add<Guid>({Tenant})"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TenantMutationIsRejectedAtCleanFlush(bool asynchronous)
    {
        var driver = new ScriptedDriver { ReaderFor = _ => Row(Tenant) };
        using var session = Open(driver);
        var entity = session.Get<TenantWidget, int>(1)!;

        entity.Tenant = Foreign;

        await Assert.That(session.Get<TenantWidget, int>(1)).IsSameReferenceAs(entity);

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await session.FlushAsync();
                }
                else
                {
                    session.Flush();
                }
            })
            .ThrowsExactly<TenantMismatchException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CrossTenantUpdateAndDeleteAreRefused(bool delete)
    {
        var driver = new ScriptedDriver { ReaderFor = _ => Row(Tenant), AffectedFor = _ => 0 };
        using var session = Open(driver);
        var entity = session.Get<TenantWidget, int>(1)!;

        if (delete)
        {
            session.Delete(entity);
        }
        else
        {
            entity.Name = "changed";
        }

        await Assert.That(session.Flush).ThrowsExactly<StaleObjectStateException>();
    }

    [Test]
    public async Task NativeEntityRowsCannotPoisonIdentityOrStaging()
    {
        var driver = new ScriptedDriver();
        using var session = Open(driver);
        var catalog = CompiledCatalog.Compile(Catalog(), Provider(driver, new RecordingBinder()));
        var tracker = catalog.CreateTracker<TenantWidget, int>((ILoaderSession)session);

        tracker.Add(new(1, Tenant, "tracked"));

        using var reader = Row(Foreign);

        reader.Read();

        await Assert
            .That(() =>
                tracker.Materialize(
                    reader,
                    default(OrderedColumns),
                    EntityRefresh.None,
                    default,
                    out _
                )
            )
            .ThrowsExactly<TenantMismatchException>();
    }

    [Test]
    public async Task ForeignDuplicateStagedRowIsRejectedBeforeDeduplication()
    {
        var driver = new ScriptedDriver();
        using var session = Open(driver);
        var tracker = CompiledCatalog
            .Compile(Catalog(), Provider(driver, new()))
            .CreateTracker<TenantWidget, int>((ILoaderSession)session);

        tracker.OpenStaging();

        using var own = Row(Tenant);
        using var foreign = Row(Foreign);

        own.Read();
        foreign.Read();
        tracker.MaterializeStaged(
            own,
            default(OrderedColumns),
            EntityRefresh.None,
            ReadMode.NoPromotion,
            out _
        );

        await Assert
            .That(() =>
                tracker.MaterializeStaged(
                    foreign,
                    default(OrderedColumns),
                    EntityRefresh.None,
                    default,
                    out _
                )
            )
            .ThrowsExactly<TenantMismatchException>();
    }

    [Test]
    public async Task PublishRevalidatesStagedOwnershipBeforeTracking()
    {
        var driver = new ScriptedDriver();
        using var session = Open(driver);
        var tracker = CompiledCatalog
            .Compile(Catalog(), Provider(driver, new()))
            .CreateTracker<TenantWidget, int>((ILoaderSession)session);

        tracker.OpenStaging();

        using var own = Row(Tenant);

        own.Read();
        var entity = tracker.MaterializeStaged(
            own,
            default(OrderedColumns),
            EntityRefresh.None,
            default,
            out _
        );

        entity.Tenant = Foreign;

        await Assert.That(tracker.PublishStaged).ThrowsExactly<TenantMismatchException>();
        await Assert.That(tracker.TryFind(1, ReadMode.NoPromotion, out _)).IsFalse();
    }

    [Test]
    public async Task RefusedStagedAddDoesNotFillTenant()
    {
        var driver = new ScriptedDriver();
        using var session = Open(driver);
        var tracker = CompiledCatalog
            .Compile(Catalog(), Provider(driver, new()))
            .CreateTracker<TenantWidget, int>((ILoaderSession)session);

        tracker.OpenStaging();

        using var row = Row(Tenant);

        row.Read();
        tracker.MaterializeStaged(
            row,
            default(OrderedColumns),
            EntityRefresh.None,
            ReadMode.NoPromotion,
            out _
        );

        var candidate = new TenantWidget(1, default, "not admitted");

        await Assert.That(() => tracker.Add(candidate)).ThrowsExactly<InvalidOperationException>();
        await Assert.That(candidate.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(tracker.TryFind(1, ReadMode.NoPromotion, out _)).IsFalse();
    }

    [Test]
    public async Task NullTenantRowIsRejectedBeforeReadingItsKey()
    {
        var driver = new ScriptedDriver();
        using var session = Open(driver);
        var tracker = CompiledCatalog
            .Compile(Catalog(), Provider(driver, new()))
            .CreateTracker<TenantWidget, int>((ILoaderSession)session);
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("tenant_id", typeof(Guid));
        table.Columns.Add("name", typeof(string));
        table.Rows.Add(DBNull.Value, DBNull.Value, "invalid");

        using var reader = table.CreateDataReader();

        reader.Read();

        await Assert
            .That(() => tracker.Load(reader, 1, ReadMode.NoPromotion))
            .ThrowsExactly<TenantMismatchException>();
    }

    [Test]
    public async Task MissingTenantHeaderIsRejectedEvenWhenNativeResultsAreEmpty()
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("name", typeof(string));

        var driver = new ScriptedDriver { ReaderFor = _ => table.CreateDataReader() };
        using var session = Open(driver);
        var query = session
            .CreateSQLQuery($"SELECT id, name FROM tenant_widgets")
            .AddEntity<TenantWidget>();

        await Assert
            .That(() => query.List())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("tenant_id");
    }

    [Test]
    public async Task GlobalSessionRefusesTenantEntities()
    {
        var driver = new ScriptedDriver();
        var factory = TenantOpeningTests.CreateFactory(driver);
        using var session = factory.OpenSession(TenantScope.Global);

        await Assert
            .That(() => session.Get<TenantWidget, int>(1))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("global");
        await Assert.That(driver.Events).IsEqualTo("");
    }

    [Test]
    public async Task TenantCriteriaPreparationPerformsNoIo()
    {
        var driver = new ScriptedDriver();
        using var session = Open(driver);

        session.Query<TenantWidget>();
        await Assert.That(driver.Events).IsEqualTo("");
    }

    [Test]
    public async Task PreCancelledGetPerformsNoIo()
    {
        var driver = new ScriptedDriver();
        using var session = Open(driver);

        await Assert
            .That(async () =>
                await session.GetAsync<TenantWidget, int>(1, new CancellationToken(true))
            )
            .Throws<OperationCanceledException>();
        await Assert.That(driver.Events).IsEqualTo("");
    }

    private static ISession Open(ScriptedDriver driver, RecordingBinder? binder = null) =>
        SessionFactory
            .Create(Provider(driver, binder ?? new()), catalog =>
                catalog.Add<TenantWidgetPersistence, TenantWidget, int, TenantWidgetSnapshot>()
            )
            .OpenSession(TenantIdentifier.From(Tenant));

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TenantCheckedBatchRollsBackEveryWrite(bool asynchronous)
    {
        var driver = new ScriptedDriver
        {
            SupportsBatches = true,
            BatchAffectedFor = command =>
                command.CommandText.StartsWith("DELETE", StringComparison.Ordinal) ? 0 : 1,
        };

        var provider = Provider(driver, new()) with { WriteBatching = WriteBatching.Atomic };
        var factory = SessionFactory.Create(provider, catalog =>
            catalog.Add<TenantWidgetPersistence, TenantWidget, int, TenantWidgetSnapshot>()
        );
        using var session = factory.OpenSession(TenantIdentifier.From(Tenant));
        var fresh = new TenantWidget(2, default, "new");

        session.Add(fresh);
        session.Delete(new TenantWidget(1, Tenant, "stale"));

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await session.FlushAsync();
                }
                else
                {
                    session.Flush();
                }
            })
            .ThrowsExactly<StaleObjectStateException>();
        await Assert.That(driver.Events).Contains("execute-in-transaction");
        await Assert.That(driver.Rollbacks).IsEqualTo(1);
        await Assert.That(driver.Commits).IsEqualTo(0);
        await Assert.That(fresh.Tenant).IsEqualTo(Tenant);

        driver.BatchAffectedFor = _ => 1;

        if (asynchronous)
        {
            await session.FlushAsync();
        }
        else
        {
            session.Flush();
        }

        await Assert.That(driver.Commits).IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TenantStaleWriteMakesExplicitTransactionRollbackOnly(bool asynchronous)
    {
        var driver = new ScriptedDriver { AffectedFor = _ => 0 };
        using var session = Open(driver);
        using var transaction = session.BeginTransaction();

        session.Delete(new TenantWidget(1, Tenant, "detached"));

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await session.FlushAsync();
                }
                else
                {
                    session.Flush();
                }
            })
            .ThrowsExactly<StaleObjectStateException>();
        await Assert.That(transaction.Commit).Throws<InvalidOperationException>();
        await Assert.That(driver.Commits).IsEqualTo(0);
    }

    private static DatabaseProvider Provider(ScriptedDriver driver, RecordingBinder binder) =>
        new(PostgreSqlDialect.Instance, binder, new ScriptedDataSource(driver))
        {
            WriteBatching = WriteBatching.None,
        };

    private static MappingCatalog Catalog()
    {
        var catalog = new MappingCatalog();

        catalog.Add<TenantWidgetPersistence, TenantWidget, int, TenantWidgetSnapshot>();

        return catalog;
    }

    private static DataTableReader Row(Guid? tenant)
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("tenant_id", typeof(Guid));
        table.Columns.Add("name", typeof(string));

        if (tenant is { } value)
        {
            table.Rows.Add(1, value, "loaded");
        }

        return table.CreateDataReader();
    }

    /// <summary>
    /// A table of tenant widgets that a DELETE changes only where both its key and its tenant
    /// parameter match a row, reporting the rows it removed.
    /// </summary>
    private sealed class TenantWidgetRows
    {
        public TenantWidgetRows(params (int Id, Guid Tenant)[] rows)
        {
            Rows = [.. rows];
            Driver = new ScriptedDriver { AffectedFor = _ => Rows.RemoveAll(IsBoundRow) };
        }

        public RecordingBinder Binder { get; } = new();

        public ScriptedDriver Driver { get; }

        public List<(int Id, Guid Tenant)> Rows { get; }

        private bool IsBoundRow((int Id, Guid Tenant) row) =>
            Binder.Calls[^2] == $"Add<Int32>({row.Id})"
            && Binder.Calls[^1] == $"Add<Guid>({row.Tenant})";
    }
}
