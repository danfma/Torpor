using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.Contenders;

/// <summary>
/// Checks once, before anything is measured, that every library does the same work: each reads the
/// same order, each load-modify-flush sends exactly one <c>UPDATE</c> that stores the new notes, and
/// each unchanged flush sends none and leaves the notes alone. PostgreSQL itself is the judge: the
/// statements are counted by <see cref="UpdateAudit"/> and the notes read back with plain SQL.
/// </summary>
public static class StoreVerification
{
    public static async Task RunAsync(string connectionString)
    {
        using var stores = OrderStores.OpenAll(connectionString);

        await VerifyReadsAsync(stores);
        await VerifyWritesAsync(stores, connectionString);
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
