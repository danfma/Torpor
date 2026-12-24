using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// The join writes by hand, one command per link, as a flush sent them when benchmark 0025 was
/// measured: alone for one link; otherwise in one batch, atomic by itself for inserts, and in a
/// transaction for deletes because each is checked.
/// </summary>
internal static class BatchJoinWrites
{
    public static async Task InsertAsync(NpgsqlDataSource source, JoinLayout layout, Link[] links)
    {
        await using var connection = await source.OpenConnectionAsync();

        if (links.Length == 1)
        {
            await using var command = new NpgsqlCommand(layout.InsertRow, connection);

            layout.BindRow(command.Parameters, links[0]);
            await command.ExecuteNonQueryAsync();

            return;
        }

        await using var batch = BatchOf(connection, layout, layout.InsertRow, links);

        await batch.ExecuteNonQueryAsync();
    }

    public static async Task DeleteAsync(NpgsqlDataSource source, JoinLayout layout, Link[] links)
    {
        await using var connection = await source.OpenConnectionAsync();

        if (links.Length == 1)
        {
            await using var command = new NpgsqlCommand(layout.DeleteRow, connection);

            layout.BindRow(command.Parameters, links[0]);

            if (await command.ExecuteNonQueryAsync() != 1)
            {
                throw new MissingLinkException(links[0].Owner);
            }

            return;
        }

        // Disposed without a commit when a link is missing, which rolls it back.
        await using var transaction = await connection.BeginTransactionAsync();
        await using var batch = BatchOf(connection, layout, layout.DeleteRow, links);

        batch.Transaction = transaction;
        await batch.ExecuteNonQueryAsync();

        for (var index = 0; index < links.Length; index++)
        {
            if (batch.BatchCommands[index].RecordsAffected != 1)
            {
                throw new MissingLinkException(links[index].Owner);
            }
        }

        await transaction.CommitAsync();
    }

    private static NpgsqlBatch BatchOf(
        NpgsqlConnection connection,
        JoinLayout layout,
        string sql,
        Link[] links
    )
    {
        var batch = new NpgsqlBatch(connection);

        foreach (var link in links)
        {
            var command = new NpgsqlBatchCommand(sql);

            layout.BindRow(command.Parameters, link);
            batch.BatchCommands.Add(command);
        }

        return batch;
    }
}
