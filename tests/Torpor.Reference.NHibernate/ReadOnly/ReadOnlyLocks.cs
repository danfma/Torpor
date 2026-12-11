using System;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Criterion;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Versions;

namespace Torpor.NHibernateReference.ReadOnly;

/// <summary>
/// Observes <c>ISession.Lock</c> of a read-only versioned instance (ADR-0032, Decision 6, which
/// refuses <see cref="LockMode.Force"/> and allows the row locks): NHibernate refuses every lock
/// stronger than the one the instance holds, <see cref="LockMode.Force"/> and
/// <see cref="LockMode.Upgrade"/> alike, with <see cref="ObjectDeletedException"/>, as if the
/// read-only instance were deleted, and sends nothing. Each test uses a ledger of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ReadOnlyLocks(ReferenceDatabase database)
{
    [Test]
    public async Task LockingAReadOnlyInstanceWithForceThrowsObjectDeletedException()
    {
        await AssertLockIsRefusedAsync(LockMode.Force);
    }

    [Test]
    public async Task LockingAReadOnlyInstanceWithUpgradeThrowsObjectDeletedException()
    {
        await AssertLockIsRefusedAsync(LockMode.Upgrade);
    }

    private async Task AssertLockIsRefusedAsync(LockMode lockMode)
    {
        var id = await SeedLedgerAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.LedgerSessions))
        {
            using var transaction = session.BeginTransaction();
            var ledger = ReadOnlyLedger(session, id);

            log.Clear();

            var failure = Assert.Throws<ObjectDeletedException>(() =>
                session.Lock(ledger, lockMode)
            );

            Console.WriteLine($"NHibernate Lock(read-only, {lockMode}): {failure.Message}");
            await Assert.That(failure.Message).Contains("attempted to lock a deleted instance");
            await Assert.That(log.Statements).IsEmpty();
            await Assert.That(session.IsReadOnly(ledger)).IsTrue();

            transaction.Commit();
        }

        await Assert
            .That(await database.IntColumnAsync(LedgerMapping.LedgerTable, "version", id))
            .IsEqualTo(5);
    }

    private static Ledger ReadOnlyLedger(ISession session, Guid id) =>
        session
            .CreateCriteria<Ledger>()
            .Add(Restrictions.IdEq(id))
            .SetReadOnly(true)
            .UniqueResult<Ledger>();

    private async Task<Guid> SeedLedgerAsync()
    {
        var id = Guid.NewGuid();

        await database.ExecuteAsync(
            $"INSERT INTO {LedgerMapping.LedgerTable} (id, version, name) VALUES ($1, 5, 'seed')",
            id
        );

        return id;
    }
}
