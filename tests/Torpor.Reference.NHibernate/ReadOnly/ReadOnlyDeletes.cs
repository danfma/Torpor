using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Criterion;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;
using Torpor.NHibernateReference.Parcels;
using Torpor.NHibernateReference.Versions;

namespace Torpor.NHibernateReference.ReadOnly;

/// <summary>
/// Observes <c>Delete</c> of a read-only instance (ADR-0032, Decision 6): it is allowed and deletes
/// the row, a versioned one checking the version the instance was read with. Once it is marked for
/// deletion, <c>IsReadOnly</c> and <c>SetReadOnly</c> refuse it. Each test uses identifiers of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ReadOnlyDeletes(ReferenceDatabase database)
{
    [Test]
    public async Task DeletingAReadOnlyInstanceDeletesItsRow()
    {
        var id = Guid.NewGuid();

        await database.SeedAsync(id, "seeded");

        using (var session = database.Sessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var parcel = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: true)!;

            session.Delete(parcel);
            transaction.Commit();
        }

        await Assert.That(await database.CommittedLabelAsync(id)).IsNull();
    }

    [Test]
    public async Task DeletingAReadOnlyVersionedInstanceChecksItsVersion()
    {
        var id = Guid.NewGuid();
        var log = new StatementLog();

        await database.ExecuteAsync(
            $"INSERT INTO {LedgerMapping.LedgerTable} (id, version, name) VALUES ($1, 5, 'seed')",
            id
        );

        using (var session = log.Open(database.LedgerSessions))
        {
            using var transaction = session.BeginTransaction();
            var ledger = session
                .CreateCriteria<Ledger>()
                .Add(Restrictions.IdEq(id))
                .SetReadOnly(true)
                .UniqueResult<Ledger>();

            session.Delete(ledger);
            transaction.Commit();
        }

        var delete = log.Statements.Single(sql =>
            sql.StartsWith("delete", StringComparison.Ordinal)
            && sql.Contains(LedgerMapping.LedgerTable + " ", StringComparison.Ordinal)
        );

        Console.WriteLine($"NHibernate read-only delete: {delete}");
        await Assert.That(delete).Contains("and version = ");
        await Assert.That(await database.RowExistsAsync(LedgerMapping.LedgerTable, id)).IsFalse();
    }

    [Test]
    public async Task TheModeOfAReadOnlyInstanceMarkedForDeletionCannotBeReadOrSet()
    {
        var id = Guid.NewGuid();

        await database.SeedAsync(id, "seeded");

        using var session = database.Sessions.OpenSession();

        session.FlushMode = FlushMode.Manual;

        using var transaction = session.BeginTransaction();
        var parcel = ReadOnlyParcelQueries.ByCriteria(session, id, readOnly: true)!;

        session.Delete(parcel);

        await Assert
            .That(() => session.IsReadOnly(parcel))
            .ThrowsExactly<HibernateException>()
            .WithMessageContaining("instance was not in a valid state");
        await Assert
            .That(() => session.SetReadOnly(parcel, false))
            .ThrowsExactly<HibernateException>()
            .WithMessageContaining("instance was not in a valid state");
    }
}
