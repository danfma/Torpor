using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// Observes <c>Update</c> of a stateless session (ADR-0033, Decision 2): it writes every column, a
/// versioned one checks and advances the version, and a row it does not find is a stale write. Each
/// test uses identifiers of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class StatelessUpdates(ReferenceDatabase database)
{
    private readonly StatelessRows _rows = new(database);

    [Test]
    public async Task UpdateSetsEveryColumnWhateverChanged()
    {
        var id = await _rows.SeedMemoAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var memo = session.Get<Memo>(id);
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace());

        memo.Title = "changed";
        session.Update(memo);

        await Assert
            .That(trace.Statements.Single())
            .IsEqualTo(
                "update stateless_memos set title = :p0, body = :p1, priority = :p2 where id = :p3"
            );
        await Assert
            .That(await database.TextColumnAsync(StatelessMapping.MemoTable, "title", id))
            .IsEqualTo("changed");
        await Assert
            .That(await database.TextColumnAsync(StatelessMapping.MemoTable, "body", id))
            .IsEqualTo("seed body");
        await Assert
            .That(await database.IntColumnAsync(StatelessMapping.MemoTable, "priority", id))
            .IsEqualTo(3);
    }

    [Test]
    public async Task UpdateOfAnInstanceNeverReadWritesItsNullsToo()
    {
        var id = await _rows.SeedMemoAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();

        session.Update(Memo.Create(id, "built", null, 9));

        await Assert
            .That(await database.TextColumnAsync(StatelessMapping.MemoTable, "title", id))
            .IsEqualTo("built");
        await Assert
            .That(await database.TextColumnAsync(StatelessMapping.MemoTable, "body", id))
            .IsNull();
        await Assert
            .That(await database.IntColumnAsync(StatelessMapping.MemoTable, "priority", id))
            .IsEqualTo(9);
    }

    [Test]
    public async Task AVersionedUpdateChecksTheVersionTheInstanceCarriesAndWritesTheNextOne()
    {
        var id = await _rows.SeedDossierAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(id);
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace());

        dossier.Title = "changed";
        session.Update(dossier);

        await Assert
            .That(trace.Statements.Single())
            .IsEqualTo(
                "update stateless_dossiers set version = :p0, title = :p1 where id = :p2 and version = :p3"
            );
        await Assert.That(dossier.Version).IsEqualTo(6);
        await Assert
            .That(await database.IntColumnAsync(StatelessMapping.DossierTable, "version", id))
            .IsEqualTo(6);
    }

    [Test]
    public async Task TheInstanceHoldsTheNextVersionBeforeItsStatementIsGenerated()
    {
        var id = await _rows.SeedDossierAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(id);
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace(() => dossier.Version));

        await Assert.That(dossier.Version).IsEqualTo(5);

        session.Update(dossier);

        // Read while the update was being generated: the instance was already one version ahead.
        await Assert.That(trace.Observed.Single()).IsEqualTo(6);
    }

    [Test]
    public async Task ASecondUpdateOfTheSameInstanceChecksTheVersionTheFirstWrote()
    {
        var id = await _rows.SeedDossierAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(id);

        session.Update(dossier);
        session.Update(dossier);

        await Assert.That(dossier.Version).IsEqualTo(7);
        await Assert
            .That(await database.IntColumnAsync(StatelessMapping.DossierTable, "version", id))
            .IsEqualTo(7);
    }

    [Test]
    public async Task AStaleUpdateThrowsAndLeavesTheInstanceOneVersionAhead()
    {
        var id = await _rows.SeedDossierAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(id);

        await database.ExecuteAsync(
            $"UPDATE {StatelessMapping.DossierTable} SET version = 9, title = 'other' WHERE id = $1",
            id
        );

        dossier.Title = "mine";

        await Assert.That(() => session.Update(dossier)).ThrowsExactly<StaleObjectStateException>();

        // The row is untouched, but the instance did not keep the version it was read with: 5 + 1.
        await Assert.That(dossier.Version).IsEqualTo(6);
        await Assert
            .That(await database.IntColumnAsync(StatelessMapping.DossierTable, "version", id))
            .IsEqualTo(9);
        await Assert
            .That(await database.TextColumnAsync(StatelessMapping.DossierTable, "title", id))
            .IsEqualTo("other");
    }

    [Test]
    public async Task UpdateOfAMissingUnversionedRowThrowsStaleObjectStateException()
    {
        using var session = database.StatelessSessions.OpenStatelessSession();

        await Assert
            .That(() => session.Update(Memo.Create(Guid.NewGuid(), "ghost", null, 1)))
            .ThrowsExactly<StaleObjectStateException>();
    }

    [Test]
    public async Task UpdateOfAMissingVersionedRowThrowsStaleObjectStateException()
    {
        var id = await _rows.SeedDossierAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var read = session.Get<Dossier>(id);

        await database.ExecuteAsync(
            $"DELETE FROM {StatelessMapping.DossierTable} WHERE id = $1",
            id
        );

        await Assert.That(() => session.Update(read)).ThrowsExactly<StaleObjectStateException>();
        await Assert
            .That(() => session.Update(Dossier.Create(Guid.NewGuid(), "ghost")))
            .ThrowsExactly<StaleObjectStateException>();
    }

    [Test]
    public async Task UpdateOfAnInstanceWithAnUntouchedLazyCollectionSendsOnlyItsOwnStatement()
    {
        var id = await _rows.SeedDossierAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(id);
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace());

        session.Update(dossier);

        await Assert.That(NHibernateUtil.IsInitialized(dossier.Sheets)).IsFalse();
        await Assert.That(trace.Statements.Single()).StartsWith("update stateless_dossiers ");
    }
}
