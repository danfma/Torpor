using System;
using System.Buffers;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// The join writes as one statement with an array per column. A delete of several links runs in a
/// transaction, as the batch does, so a missing link undoes the others.
/// </summary>
internal static class UnnestJoinWrites
{
    public static async Task InsertAsync(NpgsqlDataSource source, JoinLayout layout, Link[] links)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(layout.InsertUnnest, connection);

        layout.BindArrays(command.Parameters, links);
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>Deletes with the position of each removed link returned, which names a missing one.</summary>
    public static async Task DeleteReturningAsync(
        NpgsqlDataSource source,
        JoinLayout layout,
        Link[] links
    )
    {
        await using var connection = await source.OpenConnectionAsync();

        await using var transaction =
            links.Length == 1 ? null : await connection.BeginTransactionAsync();

        var missing = await FirstMissingAsync(connection, transaction, layout, links);

        if (missing >= 0)
        {
            throw new MissingLinkException(links[missing].Owner);
        }

        if (transaction is not null)
        {
            await transaction.CommitAsync();
        }
    }

    /// <summary>
    /// Deletes and compares the count of removed rows. Only a mismatch looks for the link: it rolls
    /// back and deletes again with the positions returned. Inside a transaction the caller began,
    /// that roll back would need a savepoint, which this does not send.
    /// </summary>
    public static async Task DeleteCountedAsync(
        NpgsqlDataSource source,
        JoinLayout layout,
        Link[] links
    )
    {
        await using var connection = await source.OpenConnectionAsync();

        await using var transaction =
            links.Length == 1 ? null : await connection.BeginTransactionAsync();

        await using var command = new NpgsqlCommand(layout.DeleteUnnest, connection, transaction);

        layout.BindArrays(command.Parameters, links);

        if (await command.ExecuteNonQueryAsync() == links.Length)
        {
            if (transaction is not null)
            {
                await transaction.CommitAsync();
            }

            return;
        }

        if (transaction is null)
        {
            throw new MissingLinkException(links[0].Owner);
        }

        await transaction.RollbackAsync();

        await using var search = await connection.BeginTransactionAsync();

        var missing = await FirstMissingAsync(connection, search, layout, links);

        if (missing < 0)
        {
            throw new InvalidOperationException(
                "The second delete found every link the first one did not."
            );
        }

        throw new MissingLinkException(links[missing].Owner);
    }

    /// <returns>The position of the first link the statement did not remove, or -1.</returns>
    private static async Task<int> FirstMissingAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        JoinLayout layout,
        Link[] links
    )
    {
        await using var command = new NpgsqlCommand(
            layout.DeleteUnnestReturning,
            connection,
            transaction
        );

        layout.BindArrays(command.Parameters, links);

        var removed = ArrayPool<bool>.Shared.Rent(links.Length);

        try
        {
            removed.AsSpan(0, links.Length).Clear();

            await using var reader = await command.ExecuteReaderAsync();

            while (await reader.ReadAsync())
            {
                removed[reader.GetInt64(0) - 1] = true;
            }

            return removed.AsSpan(0, links.Length).IndexOf(false);
        }
        finally
        {
            ArrayPool<bool>.Shared.Return(removed);
        }
    }
}
