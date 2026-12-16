using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using AtomicBatch = Torpor.Sessions.Writes.AtomicBatch<Torpor.Sessions.Tracking.PendingWriteCursor>;
using AutocommitStatement = Torpor.Sessions.Writes.AutocommitStatement<Torpor.Sessions.Tracking.PendingWriteCursor>;
using BatchInTransaction = Torpor.Sessions.Writes.BatchInTransaction<Torpor.Sessions.Tracking.PendingWriteCursor>;
using StatementsInTransaction = Torpor.Sessions.Writes.StatementsInTransaction<Torpor.Sessions.Tracking.PendingWriteCursor>;

namespace Torpor.Tests.Sessions.Writes;

/// <summary>
/// The execution each flush gets (ADR-0004, ADR-0010 Decision 3), over every combination of the
/// flush profile and the provider's batching.
/// </summary>
public sealed class WriteExecutionFactoryTests
{
    [Test]
    public async Task FailedBatchProbeCanBeRetriedAndOnlySuccessIsMemoized()
    {
        var driver = new ScriptedDriver { SupportsBatches = true };
        using var source = new RecoveringDataSource(driver);

        var provider = new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), source)
        {
            WriteBatching = WriteBatching.Atomic,
        };

        await Assert
            .That(() => WriteExecutionFactory.Create(provider))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("first probe failed");

        var recovered = WriteExecutionFactory.Create(provider);
        var repeated = WriteExecutionFactory.Create(provider);

        await Assert.That(repeated).IsSameReferenceAs(recovered);
        await Assert
            .That(
                recovered.For<PendingWriteCursor>(
                    new FlushProfile(
                        Several: true,
                        InTransaction: false,
                        HasCheckedWrite: false,
                        ReadsVersions: false
                    )
                )
            )
            .IsSameReferenceAs(AtomicBatch.Instance);
        await Assert.That(source.Probes.Count).IsEqualTo(2);
        await Assert.That(driver.Events).IsEqualTo("");
    }

    [Test]
    [Arguments(2, false)]
    [Arguments(10, false)]
    [Arguments(32, true)]
    public async Task ProbesBatchSupportOncePerProviderInstance(int calls, bool concurrent)
    {
        var driver = new ScriptedDriver { SupportsBatches = true };
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        )
        {
            WriteBatching = WriteBatching.Atomic,
        };

        if (concurrent)
        {
            Parallel.For(0, calls, _ => WriteExecutionFactory.Create(provider));
        }
        else
        {
            for (var index = 0; index < calls; index++)
            {
                _ = WriteExecutionFactory.Create(provider);
            }
        }

        await Assert.That(driver.ConnectionsCreated).IsEqualTo(1);
        await Assert.That(driver.Events).IsEqualTo("");

        // Reference identity, not a shared source or equal dialect/binder, defines a route.
        var anotherProvider = new DatabaseProvider(
            provider.Dialect,
            provider.Binder,
            provider.DataSource
        )
        {
            WriteBatching = WriteBatching.Atomic,
        };

        _ = WriteExecutionFactory.Create(anotherProvider);

        await Assert.That(driver.ConnectionsCreated).IsEqualTo(2);
    }

    [Test]
    [Arguments(false, false, false, WriteBatching.None, typeof(AutocommitStatement))]
    [Arguments(false, false, true, WriteBatching.None, typeof(AutocommitStatement))]
    [Arguments(false, true, false, WriteBatching.None, typeof(StatementsInTransaction))]
    [Arguments(false, true, true, WriteBatching.None, typeof(StatementsInTransaction))]
    [Arguments(true, false, false, WriteBatching.None, typeof(StatementsInTransaction))]
    [Arguments(true, false, true, WriteBatching.None, typeof(StatementsInTransaction))]
    [Arguments(true, true, false, WriteBatching.None, typeof(StatementsInTransaction))]
    [Arguments(true, true, true, WriteBatching.None, typeof(StatementsInTransaction))]
    [Arguments(false, false, false, WriteBatching.InTransaction, typeof(AutocommitStatement))]
    [Arguments(false, false, true, WriteBatching.InTransaction, typeof(AutocommitStatement))]
    [Arguments(false, true, false, WriteBatching.InTransaction, typeof(StatementsInTransaction))]
    [Arguments(false, true, true, WriteBatching.InTransaction, typeof(StatementsInTransaction))]
    [Arguments(true, false, false, WriteBatching.InTransaction, typeof(BatchInTransaction))]
    [Arguments(true, false, true, WriteBatching.InTransaction, typeof(BatchInTransaction))]
    [Arguments(true, true, false, WriteBatching.InTransaction, typeof(BatchInTransaction))]
    [Arguments(true, true, true, WriteBatching.InTransaction, typeof(BatchInTransaction))]
    [Arguments(false, false, false, WriteBatching.Atomic, typeof(AutocommitStatement))]
    [Arguments(false, false, true, WriteBatching.Atomic, typeof(AutocommitStatement))]
    [Arguments(false, true, false, WriteBatching.Atomic, typeof(StatementsInTransaction))]
    [Arguments(false, true, true, WriteBatching.Atomic, typeof(StatementsInTransaction))]
    [Arguments(true, false, false, WriteBatching.Atomic, typeof(AtomicBatch))]
    [Arguments(true, false, true, WriteBatching.Atomic, typeof(BatchInTransaction))]
    [Arguments(true, true, false, WriteBatching.Atomic, typeof(BatchInTransaction))]
    [Arguments(true, true, true, WriteBatching.Atomic, typeof(BatchInTransaction))]
    public async Task PicksTheExecutionOfTheFlush(
        bool several,
        bool inTransaction,
        bool hasCheckedWrite,
        WriteBatching batching,
        Type expected
    )
    {
        var factory = FactoryOf(batching, canBatch: true);

        var execution = factory.For<PendingWriteCursor>(
            new FlushProfile(
                Several: several,
                InTransaction: inTransaction,
                HasCheckedWrite: hasCheckedWrite,
                ReadsVersions: false
            )
        );

        await Assert.That(execution.GetType()).IsEqualTo(expected);
    }

    [Test]
    [Arguments(false, false, false, WriteBatching.Atomic, typeof(AutocommitStatement))]
    [Arguments(false, true, false, WriteBatching.Atomic, typeof(StatementsInTransaction))]
    [Arguments(true, false, false, WriteBatching.Atomic, typeof(AtomicBatch))]
    [Arguments(true, false, true, WriteBatching.Atomic, typeof(BatchInTransaction))]
    [Arguments(true, true, false, WriteBatching.Atomic, typeof(BatchInTransaction))]
    [Arguments(true, false, false, WriteBatching.InTransaction, typeof(BatchInTransaction))]
    [Arguments(true, false, false, WriteBatching.None, typeof(StatementsInTransaction))]
    public async Task PicksTheSameKindOfExecutionThatReadsVersionsWhenTheFlushReadsThem(
        bool several,
        bool inTransaction,
        bool hasCheckedWrite,
        WriteBatching batching,
        Type kind
    )
    {
        var factory = FactoryOf(batching, canBatch: true);

        var plain = factory.For<PendingWriteCursor>(
            new FlushProfile(
                Several: several,
                InTransaction: inTransaction,
                HasCheckedWrite: hasCheckedWrite,
                ReadsVersions: false
            )
        );

        var reading = factory.For<PendingWriteCursor>(
            new FlushProfile(
                Several: several,
                InTransaction: inTransaction,
                HasCheckedWrite: hasCheckedWrite,
                ReadsVersions: true
            )
        );

        await Assert.That(plain.GetType()).IsEqualTo(kind);
        await Assert.That(reading.GetType()).IsEqualTo(kind);
        await Assert.That(reading).IsNotSameReferenceAs(plain);
        await Assert.That(reading).IsSameReferenceAs(plain.ReadingVersions);
        await Assert.That(reading.ReadingVersions).IsSameReferenceAs(reading);
    }

    [Test]
    [Arguments(WriteBatching.None)]
    [Arguments(WriteBatching.InTransaction)]
    [Arguments(WriteBatching.Atomic)]
    public async Task SendsOneCommandPerWriteWhenTheConnectionCannotBatch(WriteBatching batching)
    {
        var factory = FactoryOf(batching, canBatch: false);

        var execution = factory.For<PendingWriteCursor>(
            new FlushProfile(
                Several: true,
                InTransaction: false,
                HasCheckedWrite: false,
                ReadsVersions: false
            )
        );

        await Assert.That(execution.GetType()).IsEqualTo(typeof(StatementsInTransaction));
    }

    [Test]
    [Arguments(WriteBatching.None, false)]
    [Arguments(WriteBatching.InTransaction, false)]
    [Arguments(WriteBatching.Atomic, true)]
    public async Task OnlyAnAtomicBatchNeedsToKnowWhetherAWriteIsChecked(
        WriteBatching batching,
        bool expected
    )
    {
        var factory = FactoryOf(batching, canBatch: true);

        await Assert.That(factory.NeedsCheckedWriteLookahead).IsEqualTo(expected);
    }

    [Test]
    public async Task ABatchlessConnectionNeverNeedsTheCheckedWriteLookahead()
    {
        var factory = FactoryOf(WriteBatching.Atomic, canBatch: false);

        await Assert.That(factory.NeedsCheckedWriteLookahead).IsFalse();
    }

    private sealed class RecoveringDataSource(ScriptedDriver driver) : DbDataSource
    {
        public List<int> Probes { get; } = [];

        public override string ConnectionString => "recovering";

        protected override DbConnection CreateDbConnection()
        {
            Probes.Add(1);

            if (Probes.Count == 1)
            {
                throw new InvalidOperationException("first probe failed");
            }

            return new ScriptedConnection(driver);
        }
    }

    private static WriteExecutionFactory FactoryOf(WriteBatching batching, bool canBatch)
    {
        var driver = new ScriptedDriver { SupportsBatches = canBatch };

        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        )
        {
            WriteBatching = batching,
        };

        return WriteExecutionFactory.Create(provider);
    }
}
