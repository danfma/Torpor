using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Versions;

/// <summary>
/// Observes NHibernate's optimistic locking by an <c>int</c> version (ADR-0010): the statements a
/// versioned update and delete send, what a stale write throws, what a membership change of an
/// inverse collection does to the owner's version, and the in-memory version after a failed flush.
/// Each test uses identifiers of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class OptimisticLockingReference(ReferenceDatabase database)
{
    private async Task<Guid> SeedLedgerAsync(string name = "seed")
    {
        var id = Guid.NewGuid();

        await database.ExecuteAsync(
            $"INSERT INTO {LedgerMapping.LedgerTable} (id, version, name) VALUES ($1, 5, $2)",
            id,
            name
        );

        return id;
    }

    [Test]
    public async Task AnUpdateSetsTheNextVersionAndChecksTheOldOne()
    {
        var id = await SeedLedgerAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.LedgerSessions))
        {
            using var transaction = session.BeginTransaction();
            var ledger = session.Get<Ledger>(id);

            log.Clear();
            ledger.Name = "renamed";
            transaction.Commit();

            await Assert.That(ledger.Version).IsEqualTo(6);
        }

        var update = log.Statements.Single(sql =>
            sql.StartsWith("update", StringComparison.Ordinal)
        );

        Console.WriteLine($"NHibernate update: {update}");
        await Assert.That(update).Contains("set version = ");
        await Assert.That(update).Contains("and version = ");
        await Assert
            .That(await database.IntColumnAsync(LedgerMapping.LedgerTable, "version", id))
            .IsEqualTo(6);
    }

    [Test]
    public async Task AStaleUpdateThrowsStaleObjectStateException()
    {
        var id = await SeedLedgerAsync();

        using var first = database.LedgerSessions.OpenSession();
        using var second = database.LedgerSessions.OpenSession();
        var stale = second.Get<Ledger>(id);

        using (var transaction = first.BeginTransaction())
        {
            first.Get<Ledger>(id).Name = "first";
            transaction.Commit();
        }

        stale.Name = "second";

        var failure = Assert.Throws<StaleObjectStateException>(() =>
        {
            using var transaction = second.BeginTransaction();

            transaction.Commit();
        });

        Console.WriteLine($"NHibernate stale: {failure.GetType().FullName}: {failure.Message}");
        await Assert
            .That(await database.IntColumnAsync(LedgerMapping.LedgerTable, "version", id))
            .IsEqualTo(6);
    }

    [Test]
    public async Task AStaleDeleteThrowsStaleObjectStateException()
    {
        var id = await SeedLedgerAsync();

        using var first = database.LedgerSessions.OpenSession();
        using var second = database.LedgerSessions.OpenSession();
        var stale = second.Get<Ledger>(id);

        using (var transaction = first.BeginTransaction())
        {
            first.Get<Ledger>(id).Name = "first";
            transaction.Commit();
        }

        Assert.Throws<StaleObjectStateException>(() =>
        {
            using var transaction = second.BeginTransaction();

            second.Delete(stale);
            transaction.Commit();
        });

        await Assert.That(await database.RowExistsAsync(LedgerMapping.LedgerTable, id)).IsTrue();
    }

    [Test]
    public async Task DeletingAVersionedRowAnotherSessionDeletedThrows()
    {
        var id = await SeedLedgerAsync();

        using var second = database.LedgerSessions.OpenSession();
        var stale = second.Get<Ledger>(id);

        await database.ExecuteAsync($"DELETE FROM {LedgerMapping.LedgerTable} WHERE id = $1", id);

        Assert.Throws<StaleObjectStateException>(() =>
        {
            using var transaction = second.BeginTransaction();

            second.Delete(stale);
            transaction.Commit();
        });
    }

    [Test]
    public async Task AddingAnEntryToAnInverseCollectionObservedOwnerVersion()
    {
        var id = await SeedLedgerAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.LedgerSessions))
        {
            using var transaction = session.BeginTransaction();
            var ledger = session.Get<Ledger>(id);

            log.Clear();
            ledger.Entries.Add(Entry.Create(Guid.NewGuid(), ledger));
            transaction.Commit();
            Console.WriteLine(
                $"NHibernate add: in-memory {ledger.Version}; {string.Join(" | ", log.Statements)}"
            );
        }

        Console.WriteLine(
            $"NHibernate add: database {await database.IntColumnAsync(LedgerMapping.LedgerTable, "version", id)}"
        );
    }

    [Test]
    public async Task RemovingAnEntryFromAnInverseCollectionObservedOwnerVersion()
    {
        var id = await SeedLedgerAsync();
        var entryId = Guid.NewGuid();
        var log = new StatementLog();

        await database.ExecuteAsync(
            $"INSERT INTO {LedgerMapping.EntryTable} (id, ledger_id) VALUES ($1, $2)",
            entryId,
            id
        );

        using (var session = log.Open(database.LedgerSessions))
        {
            using var transaction = session.BeginTransaction();
            var ledger = session.Get<Ledger>(id);
            var entry = ledger.Entries[0];

            log.Clear();
            ledger.Entries.Remove(entry);
            transaction.Commit();
            Console.WriteLine(
                $"NHibernate remove: in-memory {ledger.Version}; {string.Join(" | ", log.Statements)}"
            );
        }

        Console.WriteLine(
            $"NHibernate remove: database {await database.IntColumnAsync(LedgerMapping.LedgerTable, "version", id)}"
        );
    }

    [Test]
    public async Task TheInMemoryVersionAfterAFailedFlushIsObserved()
    {
        var id = await SeedLedgerAsync();

        using var first = database.LedgerSessions.OpenSession();
        using var second = database.LedgerSessions.OpenSession();
        var stale = second.Get<Ledger>(id);

        using (var transaction = first.BeginTransaction())
        {
            first.Get<Ledger>(id).Name = "first";
            transaction.Commit();
        }

        stale.Name = "second";

        Assert.Throws<StaleObjectStateException>(() =>
        {
            using var transaction = second.BeginTransaction();

            transaction.Commit();
        });

        Console.WriteLine($"NHibernate in-memory version after a failed flush: {stale.Version}");
        await Task.CompletedTask;
    }

    [Test]
    public async Task ANewVersionedEntityIsInsertedWithVersionOne()
    {
        var id = Guid.NewGuid();

        using (var session = database.LedgerSessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();

            session.Save(Ledger.Create(id, "new"));
            transaction.Commit();
        }

        await Assert
            .That(await database.IntColumnAsync(LedgerMapping.LedgerTable, "version", id))
            .IsEqualTo(1);
    }
}
