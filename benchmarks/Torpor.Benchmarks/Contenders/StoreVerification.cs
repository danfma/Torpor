using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.Tags;

namespace Torpor.Benchmarks.Contenders;

/// <summary>
/// Checks once, before anything is measured, that every library does the same work: each reads the
/// same order, each load-modify-flush sends exactly one <c>UPDATE</c> that stores the new notes,
/// and each unchanged flush sends none and leaves the notes alone. PostgreSQL itself is the judge:
/// the statements are counted by <see cref="UpdateAudit"/> and the notes read back with plain SQL.
/// The flush-many contenders are checked the same way: N inserted rows for N new orders, and N
/// <c>UPDATE</c>s that store N new notes for N changed orders. The native SQL contenders last: each
/// reads the seeded version, and each native <c>UPDATE</c> affects one row and stores the notes.
/// </summary>
public static class StoreVerification
{
    public static async Task RunAsync(string connectionString)
    {
        using var stores = OrderStores.OpenAll(connectionString);

        await VerifyReadsAsync(stores);
        await VerifyWritesAsync(stores, connectionString);
        await VerifyFlushesAsync(stores, connectionString);
        await VerifyNativeSqlAsync(stores, connectionString);
        await VerifyUnversionedWritesAsync(stores);
    }

    private static async Task VerifyReadsAsync(OrderStores stores)
    {
        var id = SeedOrders.IdAt(SeedOrders.ReadRow);
        var expected = Describe(await stores.Torpor.FindAsync(id));

        var readers = new List<(string Library, Func<OrderId, Task<Order?>> Find)>
        {
            ("EF Core", stores.EfCore.FindAsync),
            ("EF Core compiled", stores.EfCoreCompiled.FindAsync),
            ("Dapper", stores.Dapper.FindAsync),
            ("Dapper.AOT", stores.DapperAot.FindAsync),
            ("NHibernate", stores.NHibernate.FindAsync),
        };

        foreach (var (library, find) in readers)
        {
            var actual = Describe(await find(id));

            if (actual != expected)
            {
                throw new InvalidOperationException(
                    $"{library} read {actual}, but Torpor read {expected}."
                );
            }
        }

        Console.WriteLine($"// Verified: every library reads {expected}");
    }

    private static async Task VerifyWritesAsync(OrderStores stores, string connectionString)
    {
        var id = SeedOrders.IdAt(SeedOrders.WrittenRow);

        var writers = new List<(
            string Library,
            Func<OrderId, Task> Annotate,
            Func<OrderId, Task> LoadUnchanged
        )>
        {
            ("Torpor", stores.Torpor.AnnotateAsync, stores.Torpor.LoadUnchangedAsync),
            ("EF Core", stores.EfCore.AnnotateAsync, stores.EfCore.LoadUnchangedAsync),
            (
                "EF Core compiled",
                stores.EfCoreCompiled.AnnotateAsync,
                stores.EfCoreCompiled.LoadUnchangedAsync
            ),
            ("Dapper", stores.Dapper.AnnotateAsync, stores.Dapper.LoadUnchangedAsync),
            ("Dapper.AOT", stores.DapperAot.AnnotateAsync, stores.DapperAot.LoadUnchangedAsync),
            ("NHibernate", stores.NHibernate.AnnotateAsync, stores.NHibernate.LoadUnchangedAsync),
            (
                "Dapper in a transaction (control)",
                stores.Dapper.AnnotateInTransactionAsync,
                stores.Dapper.LoadUnchangedAsync
            ),
        };

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var audit = await UpdateAudit.StartAsync(connectionString);

        foreach (var (library, annotate, loadUnchanged) in writers)
        {
            var notesBefore = await ReadNotesAsync(dataSource, id);
            var modified = await audit.CountAsync(() => annotate(id));
            var notesModified = await ReadNotesAsync(dataSource, id);
            var unchanged = await audit.CountAsync(() => loadUnchanged(id));
            var notesUnchanged = await ReadNotesAsync(dataSource, id);

            if (modified != 1 || unchanged != 0)
            {
                throw new InvalidOperationException(
                    $"{library} sent {modified} UPDATE(s) for a change (expected 1) and {unchanged} for no change (expected 0)."
                );
            }

            if (notesModified != OrderNotes.Next(notesBefore) || notesUnchanged != notesModified)
            {
                throw new InvalidOperationException(
                    $"{library} left the notes '{notesBefore}' -> '{notesModified}' after a change (expected '{OrderNotes.Next(notesBefore)}') and '{notesUnchanged}' after no change."
                );
            }

            Console.WriteLine(
                $"// Verified: {library} sends 1 UPDATE that stores the new notes, and none for an unchanged flush"
            );
        }
    }

    private static async Task VerifyFlushesAsync(OrderStores stores, string connectionString)
    {
        const int count = 10;

        var ids = SeedOrders.IdsFrom(SeedOrders.FirstFlushedRow, count);

        var flushers = new List<(
            string Library,
            Func<int, Task> InsertNew,
            Func<IReadOnlyList<OrderId>, Task> AnnotateMany
        )>
        {
            ("Torpor", stores.Torpor.InsertNewAsync, stores.Torpor.AnnotateManyAsync),
            (
                "Torpor per command (control)",
                stores.TorporPerCommand.InsertNewAsync,
                stores.TorporPerCommand.AnnotateManyAsync
            ),
            (
                "EF Core compiled",
                stores.EfCoreCompiled.InsertNewAsync,
                stores.EfCoreCompiled.AnnotateManyAsync
            ),
        };

        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var audit = await UpdateAudit.StartAsync(connectionString);

        foreach (var (library, insertNew, annotateMany) in flushers)
        {
            var rowsBefore = await CountInsertedAsync(dataSource);

            await insertNew(count);

            var inserted = await CountInsertedAsync(dataSource) - rowsBefore;
            var notesBefore = await ReadAllNotesAsync(dataSource, ids);
            var updates = await audit.CountAsync(() => annotateMany(ids));
            var notesAfter = await ReadAllNotesAsync(dataSource, ids);

            var stored = Enumerable
                .Range(0, count)
                .Count(index => notesAfter[index] == OrderNotes.Next(notesBefore[index]));

            if (inserted != count || updates != count || stored != count)
            {
                throw new InvalidOperationException(
                    $"{library} inserted {inserted} row(s) for {count} new orders, and sent {updates} UPDATE(s) that stored {stored} new notes for {count} changed orders (expected {count} each)."
                );
            }

            Console.WriteLine(
                $"// Verified: {library} inserts {count} rows for {count} new orders, and sends {count} UPDATEs that store {count} new notes"
            );
        }

        BenchmarkDatabase.DeleteInsertedOrders(connectionString);
    }

    // Last on purpose: it writes the notes of the written row, then restores what it read first.
    private static async Task VerifyNativeSqlAsync(OrderStores stores, string connectionString)
    {
        var readId = SeedOrders.IdAt(SeedOrders.ReadRow);
        var writtenId = SeedOrders.IdAt(SeedOrders.WrittenRow);

        var natives = new List<(
            string Library,
            Func<OrderId, Task<int>> Version,
            Func<OrderId, Task<int>> StampNotes
        )>
        {
            ("Torpor", stores.Torpor.VersionAsync, stores.Torpor.StampNotesAsync),
            ("EF Core", stores.EfCore.VersionAsync, stores.EfCore.StampNotesAsync),
            ("Dapper", stores.Dapper.VersionAsync, stores.Dapper.StampNotesAsync),
            ("Dapper.AOT", stores.DapperAot.VersionAsync, stores.DapperAot.StampNotesAsync),
            ("NHibernate", stores.NHibernate.VersionAsync, stores.NHibernate.StampNotesAsync),
        };

        await using var dataSource = NpgsqlDataSource.Create(connectionString);

        var originalNotes = await ReadNotesAsync(dataSource, writtenId);

        try
        {
            foreach (var (library, version, stampNotes) in natives)
            {
                var actualVersion = await version(readId);

                if (actualVersion != SeedOrders.Version)
                {
                    throw new InvalidOperationException(
                        $"{library} read version {actualVersion} through native SQL (expected {SeedOrders.Version})."
                    );
                }

                await RestoreNotesAsync(dataSource, writtenId, originalNotes);

                var affected = await stampNotes(writtenId);
                var notes = await ReadNotesAsync(dataSource, writtenId);

                if (affected != 1 || notes != OrderNotes.Stamped)
                {
                    throw new InvalidOperationException(
                        $"{library} affected {affected} row(s) (expected 1) and left the notes '{notes}' after a native UPDATE (expected '{OrderNotes.Stamped}')."
                    );
                }

                Console.WriteLine(
                    $"// Verified: {library} reads the version and runs a native UPDATE that affects 1 row and stores the notes"
                );
            }
        }
        finally
        {
            await RestoreNotesAsync(dataSource, writtenId, originalNotes);
        }
    }

    // The unversioned entity has no audit trigger: PostgreSQL's own rows are the judge, read back
    // through the control's plain SELECT, so a library that skipped a write or wrote it twice shows.
    private static async Task VerifyUnversionedWritesAsync(OrderStores stores)
    {
        const int count = 10;

        var id = SeedTags.IdAt(SeedTags.WrittenRow);
        var ids = SeedTags.IdsFrom(SeedTags.FirstFlushedRow, count);

        var writers = new List<(
            string Library,
            Func<Guid, Task> Relabel,
            Func<IReadOnlyList<Guid>, Task> RelabelMany
        )>
        {
            ("Torpor", stores.TorporTags.RelabelAsync, stores.TorporTags.RelabelManyAsync),
            (
                "Torpor per command (control)",
                stores.TorporPerCommandTags.RelabelAsync,
                stores.TorporPerCommandTags.RelabelManyAsync
            ),
            (
                "Hand-written Npgsql (control)",
                stores.HandWrittenTags.RelabelAsync,
                stores.HandWrittenTags.RelabelManyAsync
            ),
        };

        foreach (var (library, relabel, relabelMany) in writers)
        {
            var before = await stores.HandWrittenTags.LabelAsync(id);

            await relabel(id);

            var after = await stores.HandWrittenTags.LabelAsync(id);
            var manyBefore = await ReadAllLabelsAsync(stores, ids);

            await relabelMany(ids);

            var manyAfter = await ReadAllLabelsAsync(stores, ids);

            var flipped = Enumerable
                .Range(0, count)
                .Count(index => manyAfter[index] == TagLabels.Next(manyBefore[index]));

            if (after != TagLabels.Next(before) || flipped != count)
            {
                throw new InvalidOperationException(
                    $"{library} left the label '{before}' -> '{after}' after one change (expected '{TagLabels.Next(before)}') and flipped {flipped} of {count} labels after a flush of {count} changes."
                );
            }

            Console.WriteLine(
                $"// Verified: {library} stores the new label of one tag and of {count} tags changed in one flush"
            );
        }
    }

    private static async Task<string[]> ReadAllLabelsAsync(
        OrderStores stores,
        IReadOnlyList<Guid> ids
    )
    {
        var labels = new string[ids.Count];

        for (var index = 0; index < ids.Count; index++)
        {
            labels[index] = await stores.HandWrittenTags.LabelAsync(ids[index]);
        }

        return labels;
    }

    private static async Task RestoreNotesAsync(
        NpgsqlDataSource dataSource,
        OrderId id,
        string? notes
    )
    {
        await using var command = dataSource.CreateCommand(
            "UPDATE orders SET notes = $1 WHERE id = $2"
        );

        command.Parameters.Add(new NpgsqlParameter<string?> { TypedValue = notes });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id.Value });

        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountInsertedAsync(NpgsqlDataSource dataSource)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT count(*) FROM orders WHERE number = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = NewOrders.Number });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task<string?[]> ReadAllNotesAsync(
        NpgsqlDataSource dataSource,
        IReadOnlyList<OrderId> ids
    )
    {
        var notes = new string?[ids.Count];

        for (var index = 0; index < ids.Count; index++)
        {
            notes[index] = await ReadNotesAsync(dataSource, ids[index]);
        }

        return notes;
    }

    private static async Task<string?> ReadNotesAsync(NpgsqlDataSource dataSource, OrderId id)
    {
        await using var command = dataSource.CreateCommand(
            "SELECT notes FROM orders WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id.Value });

        return await command.ExecuteScalarAsync() as string;
    }

    private static string Describe(Order? order) =>
        order is null
            ? "no order"
            : $"{order.Id.Value} {order.Number.Value} {order.Status} '{order.Notes}' {order.PlacedAt:O} v{order.Version} {order.Total.Amount} {order.Total.Currency.Value}";
}
