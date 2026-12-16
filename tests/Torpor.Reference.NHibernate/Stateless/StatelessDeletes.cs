using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Exceptions;
using Npgsql;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// Observes <c>Delete</c> of a stateless session (ADR-0033, Decision 2): one statement by identifier
/// (and version), a missing row is a stale write whose exception depends on the version, and nothing
/// cascades. Each test uses identifiers of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class StatelessDeletes(ReferenceDatabase database)
{
    private readonly StatelessRows _rows = new(database);

    [Test]
    public async Task ADeleteIsOneStatementByIdentifier()
    {
        var id = await _rows.SeedMemoAsync();
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace());

        using var session = database.StatelessSessions.OpenStatelessSession();

        session.Delete(Memo.Create(id, "unread", null, 0));

        await Assert
            .That(trace.Statements.Single())
            .IsEqualTo("delete from stateless_memos where id = :p0");
        await Assert.That(await database.RowExistsAsync(StatelessMapping.MemoTable, id)).IsFalse();
    }

    [Test]
    public async Task ADeleteOfAMissingUnversionedRowThrowsTheBaseStaleStateException()
    {
        using var session = database.StatelessSessions.OpenStatelessSession();

        // Not StaleObjectStateException, which the unversioned update of a missing row throws.
        await Assert
            .That(() => session.Delete(Memo.Create(Guid.NewGuid(), "ghost", null, 0)))
            .ThrowsExactly<StaleStateException>()
            .WithMessageContaining("Unexpected row count: 0; expected: 1");
    }

    [Test]
    public async Task AVersionedDeleteChecksTheVersionAndAMissingRowThrowsStaleObjectStateException()
    {
        var id = await _rows.SeedDossierAsync();
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace());

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(id);

        trace.Clear();
        session.Delete(dossier);

        await Assert
            .That(trace.Statements.Single())
            .IsEqualTo("delete from stateless_dossiers where id = :p0 and version = :p1");
        await Assert
            .That(await database.RowExistsAsync(StatelessMapping.DossierTable, id))
            .IsFalse();

        await Assert.That(() => session.Delete(dossier)).ThrowsExactly<StaleObjectStateException>();
        await Assert
            .That(() => session.Delete(Dossier.Create(Guid.NewGuid(), "ghost")))
            .ThrowsExactly<StaleObjectStateException>();
    }

    [Test]
    public async Task AStaleVersionedDeleteLeavesTheRow()
    {
        var id = await _rows.SeedDossierAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(id);

        await database.ExecuteAsync(
            $"UPDATE {StatelessMapping.DossierTable} SET version = 9 WHERE id = $1",
            id
        );

        await Assert.That(() => session.Delete(dossier)).ThrowsExactly<StaleObjectStateException>();
        await Assert
            .That(await database.RowExistsAsync(StatelessMapping.DossierTable, id))
            .IsTrue();
    }

    [Test]
    public async Task DeletingAParentLoadsAndDeletesItsChildrenNever()
    {
        var id = await _rows.SeedDossierAsync();
        var sheetId = await _rows.SeedSheetAsync(id);

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(id);
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace());

        // Only the database's foreign key answers: no statement reads or deletes the sheets.
        var failure = await Assert
            .That(() => session.Delete(dossier))
            .ThrowsExactly<GenericADOException>();

        await Assert.That(trace.Statements.Single()).StartsWith("delete from stateless_dossiers ");
        await Assert.That(failure!.InnerException).IsTypeOf<PostgresException>();
        await Assert
            .That(((PostgresException)failure!.InnerException!).SqlState)
            .IsEqualTo("23503");
        await Assert
            .That(await database.RowExistsAsync(StatelessMapping.SheetTable, sheetId))
            .IsTrue();
    }
}
