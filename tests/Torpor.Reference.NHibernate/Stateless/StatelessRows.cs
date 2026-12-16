using System;
using System.Globalization;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>Seeds committed rows of the stateless mapping outside NHibernate and counts what a transaction has sent.</summary>
/// <param name="database">The database.</param>
public sealed class StatelessRows(ReferenceDatabase database)
{
    /// <summary>Commits a memo with the title <c>seed</c>, the body <c>seed body</c> and the priority 3.</summary>
    /// <returns>The identifier.</returns>
    public async Task<Guid> SeedMemoAsync()
    {
        var id = Guid.NewGuid();

        await database.ExecuteAsync(
            $"INSERT INTO {StatelessMapping.MemoTable} (id, title, body, priority) VALUES ($1, 'seed', 'seed body', 3)",
            id
        );

        return id;
    }

    /// <summary>Commits a dossier with the title <c>seed</c> and the version 5.</summary>
    /// <returns>The identifier.</returns>
    public async Task<Guid> SeedDossierAsync()
    {
        var id = Guid.NewGuid();

        await database.ExecuteAsync(
            $"INSERT INTO {StatelessMapping.DossierTable} (id, version, title) VALUES ($1, 5, 'seed')",
            id
        );

        return id;
    }

    /// <summary>Commits a sheet of a dossier.</summary>
    /// <param name="dossierId">The dossier the sheet belongs to.</param>
    /// <returns>The identifier.</returns>
    public async Task<Guid> SeedSheetAsync(Guid dossierId)
    {
        var id = Guid.NewGuid();

        await database.ExecuteAsync(
            $"INSERT INTO {StatelessMapping.SheetTable} (id, dossier_id) VALUES ($1, $2)",
            id,
            dossierId
        );

        return id;
    }

    /// <summary>Commits a binder.</summary>
    /// <returns>The identifier.</returns>
    public async Task<Guid> SeedBinderAsync()
    {
        var id = Guid.NewGuid();

        await database.ExecuteAsync(
            $"INSERT INTO {StatelessMapping.BinderTable} (id) VALUES ($1)",
            id
        );

        return id;
    }

    /// <summary>
    /// Counts the memos the open transaction of a session has written to the database so far,
    /// through a command of its own, so a batcher holding statements back stays unaware of it.
    /// </summary>
    /// <param name="session">A session with an open transaction.</param>
    /// <returns>The number of rows the transaction has inserted into the memos table.</returns>
    public static async Task<long> SentMemosAsync(IStatelessSession session)
    {
        await using var command = session.Connection.CreateCommand();

        session.GetCurrentTransaction()!.Enlist(command);
        command.CommandText =
            $"SELECT count(*) FROM {StatelessMapping.MemoTable} WHERE xmin = (txid_current() % 4294967296)::text::xid";

        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }
}
