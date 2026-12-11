using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Criterion;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Versions;

namespace Torpor.NHibernateReference.ReadOnly;

/// <summary>
/// Observes a membership change of a read-only owner's collection (ADR-0032, Decision 4, which
/// deviates by refusing it): NHibernate still dirty-checks the collections of a read-only owner and
/// cascades to them, and it increments the owner's version in the database with a version-only
/// <c>UPDATE</c> that writes none of the owner's own changes. It does not copy the new version into
/// the read-only instance, which keeps the version it was read with. Each test uses a ledger of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ReadOnlyCollections(ReferenceDatabase database)
{
    [Test]
    public async Task AddingToTheCollectionOfAReadOnlyOwnerInsertsTheMemberAndIncrementsTheStoredVersion()
    {
        var id = await SeedLedgerAsync();
        var entryId = Guid.NewGuid();
        var log = new StatementLog();

        using (var session = log.Open(database.LedgerSessions))
        {
            using var transaction = session.BeginTransaction();
            var ledger = ReadOnlyLedger(session, id);

            log.Clear();
            ledger.Entries.Add(Entry.Create(entryId, ledger));
            transaction.Commit();
            Console.WriteLine($"NHibernate read-only add: {string.Join(" | ", log.Statements)}");

            await Assert.That(ledger.Version).IsEqualTo(5);
        }

        await Assert
            .That(log.IndexOf("insert", LedgerMapping.EntryTable))
            .IsGreaterThanOrEqualTo(0);
        await Assert
            .That(log.IndexOf("update", LedgerMapping.LedgerTable + " "))
            .IsGreaterThan(log.IndexOf("insert", LedgerMapping.EntryTable));
        await Assert
            .That(await database.RowExistsAsync(LedgerMapping.EntryTable, entryId))
            .IsTrue();
        await Assert
            .That(await database.IntColumnAsync(LedgerMapping.LedgerTable, "version", id))
            .IsEqualTo(6);
    }

    [Test]
    public async Task RemovingFromTheCollectionOfAReadOnlyOwnerIncrementsTheStoredVersion()
    {
        var id = await SeedLedgerAsync();
        var entryId = Guid.NewGuid();

        await database.ExecuteAsync(
            $"INSERT INTO {LedgerMapping.EntryTable} (id, ledger_id) VALUES ($1, $2)",
            entryId,
            id
        );

        using (var session = database.LedgerSessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var ledger = ReadOnlyLedger(session, id);

            ledger.Entries.Remove(ledger.Entries.Single());
            transaction.Commit();

            await Assert.That(ledger.Version).IsEqualTo(5);
        }

        await Assert
            .That(await database.IntColumnAsync(LedgerMapping.LedgerTable, "version", id))
            .IsEqualTo(6);
    }

    [Test]
    public async Task AChangeOfAReadOnlyOwnerBesideACollectionChangeIsNotWritten()
    {
        var id = await SeedLedgerAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.LedgerSessions))
        {
            using var transaction = session.BeginTransaction();
            var ledger = ReadOnlyLedger(session, id);

            ledger.Name = "renamed";
            ledger.Entries.Add(Entry.Create(Guid.NewGuid(), ledger));
            transaction.Commit();
        }

        var update = log.Statements.Single(sql =>
            sql.StartsWith("update", StringComparison.Ordinal)
        );

        Console.WriteLine($"NHibernate read-only rename and add: {update}");
        await Assert
            .That(update)
            .IsEqualTo("update ledgers set version = ? where id = ? and version = ?");
        await Assert
            .That(await database.TextColumnAsync(LedgerMapping.LedgerTable, "name", id))
            .IsEqualTo("seed");
        await Assert
            .That(await database.IntColumnAsync(LedgerMapping.LedgerTable, "version", id))
            .IsEqualTo(6);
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
