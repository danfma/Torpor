using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// Checks once, before anything is measured, that every join write contender stores and removes
/// exactly its links, and that a delete with a link already gone fails. By hand, the failure names
/// that link's owner and removes nothing, which only the many owners shape can tell apart. For a
/// Torpor flush only the failure itself is checked, with every link gone.
/// </summary>
public static class JoinWriteVerification
{
    private delegate Task Write(NpgsqlDataSource source, JoinLayout layout, Link[] links);

    private static readonly int[] RowCounts = [1, 10];

    public static async Task RunAsync(string connectionString)
    {
        foreach (var shape in Enum.GetValues<JoinKeyShape>())
        {
            var layout = JoinLayout.Of(shape);
            using var storage = new JoinStorage(connectionString, layout);

            storage.Create();

            // Many owners hold two links each, so it has no operation of one row.
            foreach (
                var rows in RowCounts.Where(rows => shape != JoinKeyShape.ManyOwners || rows > 1)
            )
            {
                var sets = LinkSets.Of(shape, rows);

                await VerifyAsync(
                    storage,
                    layout,
                    sets,
                    "batch",
                    BatchJoinWrites.InsertAsync,
                    BatchJoinWrites.DeleteAsync
                );

                await VerifyAsync(
                    storage,
                    layout,
                    sets,
                    "unnest, returning",
                    UnnestJoinWrites.InsertAsync,
                    UnnestJoinWrites.DeleteReturningAsync
                );

                await VerifyAsync(
                    storage,
                    layout,
                    sets,
                    "unnest, counted",
                    UnnestJoinWrites.InsertAsync,
                    UnnestJoinWrites.DeleteCountedAsync
                );
            }

            Console.WriteLine($"// Verified: join writes of the {shape} shape");
        }

        await VerifyTorporAsync(connectionString);
    }

    private static async Task VerifyAsync(
        JoinStorage storage,
        JoinLayout layout,
        Link[][] sets,
        string contender,
        Write insert,
        Write delete
    )
    {
        var links = sets[0];

        storage.Restore([]);

        var filler = await CountAsync(storage.DataSource, layout);

        await insert(storage.DataSource, layout, links);
        await ExpectAsync(storage.DataSource, layout, filler + links.Length, contender, "insert");
        await ExpectStoredAsync(storage.DataSource, layout, links, contender);
        await delete(storage.DataSource, layout, links);
        await ExpectAsync(storage.DataSource, layout, filler, contender, "delete");

        // Every link but the last is stored, so the last one is the missing one.
        var stored = links[..^1];

        storage.Restore(stored.Length == 0 ? [] : [stored]);

        try
        {
            await delete(storage.DataSource, layout, links);
        }
        catch (MissingLinkException missing) when (missing.Owner == links[^1].Owner)
        {
            await ExpectAsync(
                storage.DataSource,
                layout,
                filler + stored.Length,
                contender,
                "failed delete"
            );

            return;
        }

        throw new InvalidOperationException($"{contender} did not report the missing link.");
    }

    private static async Task VerifyTorporAsync(string connectionString)
    {
        var layout = JoinLayout.Of(JoinKeyShape.LongKeys);
        using var storage = new JoinStorage(connectionString, layout);

        storage.Create();

        foreach (var rows in RowCounts)
        {
            var sets = LinkSets.Of(JoinKeyShape.LongKeys, rows);
            var torpor = new TorporJoinWrites(storage.DataSource);

            try
            {
                await VerifyFlushAsync(storage, layout, sets, torpor);
            }
            finally
            {
                torpor.Close();
            }
        }

        Console.WriteLine("// Verified: join writes of a Torpor flush");
    }

    private static async Task VerifyFlushAsync(
        JoinStorage storage,
        JoinLayout layout,
        Link[][] sets,
        TorporJoinWrites torpor
    )
    {
        storage.Restore([]);

        var filler = await CountAsync(storage.DataSource, layout);
        var written = sets.Sum(links => links.Length);

        torpor.PrepareInserts(sets);
        await torpor.FlushAsync();
        torpor.Close();
        await ExpectAsync(storage.DataSource, layout, filler + written, "Torpor", "insert");
        await ExpectStoredAsync(storage.DataSource, layout, sets[^1], "Torpor");

        torpor.PrepareDeletes(sets);
        await torpor.FlushAsync();
        torpor.Close();
        await ExpectAsync(storage.DataSource, layout, filler, "Torpor", "delete");

        storage.Restore(sets);
        torpor.PrepareDeletes(sets);
        storage.Restore([]);

        try
        {
            await torpor.FlushAsync();
        }
        catch (StaleObjectStateException)
        {
            return;
        }

        throw new InvalidOperationException("Torpor did not report the missing links.");
    }

    private static async Task ExpectStoredAsync(
        NpgsqlDataSource source,
        JoinLayout layout,
        Link[] links,
        string contender
    )
    {
        foreach (var link in links)
        {
            // The checked delete of one link, rolled back, says whether the row is there.
            await using var connection = await source.OpenConnectionAsync();
            await using var transaction = await connection.BeginTransactionAsync();
            await using var command = new NpgsqlCommand(layout.DeleteRow, connection, transaction);

            layout.BindRow(command.Parameters, link);

            if (await command.ExecuteNonQueryAsync() != 1)
            {
                throw new InvalidOperationException($"{contender} did not store {link}.");
            }
        }
    }

    private static async Task<long> CountAsync(NpgsqlDataSource source, JoinLayout layout)
    {
        await using var command = source.CreateCommand($"SELECT count(*) FROM {layout.LinkTable}");

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExpectAsync(
        NpgsqlDataSource source,
        JoinLayout layout,
        long expected,
        string contender,
        string operation
    )
    {
        var rows = await CountAsync(source, layout);

        if (rows != expected)
        {
            throw new InvalidOperationException(
                $"{contender}: {rows} rows after a {operation}, expected {expected}."
            );
        }
    }
}
