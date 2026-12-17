using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.Contenders;

/// <summary>
/// Checks once, before anything is measured, that the contenders of the stateless write benchmarks
/// (ADR-0033) do the same work on the same rows. PostgreSQL is the judge. Each contender, over the
/// same new orders: writes exactly the row the others write, every column of it (read back whole and
/// compared with the row the domain implies); sends one <c>UPDATE</c> per order (counted by
/// <see cref="UpdateAudit"/>); and commits once, which a failing last statement shows by leaving
/// nothing of the earlier ones. A version check shows the same way: the same update after another
/// writer changed one row fails and changes none. The count crosses NHibernate's batch size, so a
/// batched contender sends a full batch and a partial one.
/// </summary>
public static class StatelessVerification
{
    private const int Count = NHibernateBatchSize + 200;
    private const int NHibernateBatchSize = Hibernate.NHibernateOrderWrites.BatchSize;

    private const string Nothing = "∅";

    // The row of a new order. Only its version differs, by contender: Torpor inserts the version the
    // instance holds (0), NHibernate seeds a version it manages itself (1). It is the same column
    // written once; the update below starts from the version the stored row holds.
    private static string Inserted(int version) =>
        $"{NewOrders.Number}|draft|{Nothing}|{Nothing}|{version}|99.9|BRL|{Nothing}";

    private const string Updated =
        $"{NewOrders.Number}|draft|{OrderNotes.First}|{Nothing}|1|99.9|BRL|{Nothing}";

    public static async Task RunAsync(string connectionString)
    {
        using var stores = OrderStores.OpenAll(connectionString);

        var contenders = ContendersOf(stores);

        await using var dataSource = NpgsqlDataSource.Create(connectionString);

        try
        {
            foreach (var contender in contenders)
            {
                await VerifyInsertAsync(contender, dataSource, connectionString);
                await VerifyInsertIsAllOrNothingAsync(contender, dataSource, connectionString);
            }

            await using var audit = await UpdateAudit.StartAsync(connectionString);

            foreach (var contender in contenders)
            {
                await VerifyUpdateAsync(contender, dataSource, connectionString, audit);
                await VerifyUpdateChecksTheVersionAsync(contender, dataSource, connectionString);
            }
        }
        finally
        {
            BenchmarkDatabase.DeleteInsertedOrders(connectionString);
        }
    }

    private static async Task VerifyInsertAsync(
        Contender contender,
        NpgsqlDataSource dataSource,
        string connectionString
    )
    {
        BenchmarkDatabase.DeleteInsertedOrders(connectionString);

        var orders = NewOrders.Create(Count);

        await contender.Insert(orders);

        await ExpectRowsAsync(
            contender,
            dataSource,
            orders,
            Inserted(contender.InsertedVersion),
            "an insert"
        );

        Console.WriteLine(
            $"// Verified: {contender.Library} inserts {Count} identical rows with every column"
        );
    }

    private static async Task VerifyInsertIsAllOrNothingAsync(
        Contender contender,
        NpgsqlDataSource dataSource,
        string connectionString
    )
    {
        BenchmarkDatabase.DeleteInsertedOrders(connectionString);

        var existing = NewOrders.Create(1);

        await StoredOrders.InsertAsync(connectionString, existing);

        // The last order has the identifier of the stored one: its statement is the one that fails.
        var orders = NewOrders.Create(Count - 1).Append(Duplicate(existing[0])).ToArray();

        await ExpectFailureAsync(contender, "insert", () => contender.Insert(orders));

        var rows = await CountAsync(dataSource, "number = $1", NewOrders.Number);

        if (rows != 1)
        {
            throw new InvalidOperationException(
                $"{contender.Library} left {rows} rows after an insert whose last statement failed (expected the 1 stored): it does not commit once."
            );
        }

        Console.WriteLine(
            $"// Verified: {contender.Library} commits an insert once: a failing last statement leaves nothing"
        );
    }

    private static async Task VerifyUpdateAsync(
        Contender contender,
        NpgsqlDataSource dataSource,
        string connectionString,
        UpdateAudit audit
    )
    {
        BenchmarkDatabase.DeleteInsertedOrders(connectionString);

        var orders = NewOrders.Create(Count);

        await StoredOrders.InsertAsync(connectionString, orders);

        var run = await contender.PrepareUpdate(orders);
        var updates = await audit.CountAsync(run);

        if (updates != Count)
        {
            throw new InvalidOperationException(
                $"{contender.Library} sent {updates} UPDATE statement(s) for {Count} changed orders (expected {Count})."
            );
        }

        await ExpectRowsAsync(contender, dataSource, orders, Updated, "an update");

        Console.WriteLine(
            $"// Verified: {contender.Library} sends {Count} UPDATEs that write the same row and advance its version"
        );
    }

    private static async Task VerifyUpdateChecksTheVersionAsync(
        Contender contender,
        NpgsqlDataSource dataSource,
        string connectionString
    )
    {
        BenchmarkDatabase.DeleteInsertedOrders(connectionString);

        var orders = NewOrders.Create(Count);

        await StoredOrders.InsertAsync(connectionString, orders);

        var run = await contender.PrepareUpdate(orders);

        // Another writer moves one row on after the orders were read: that update must find no row.
        await using (
            var command = dataSource.CreateCommand("UPDATE orders SET version = 5 WHERE id = $1")
        )
        {
            command.Parameters.Add(
                new NpgsqlParameter<Guid> { TypedValue = orders[Count / 2].Id.Value }
            );

            await command.ExecuteNonQueryAsync();
        }

        await ExpectFailureAsync(contender, "update", run);

        var changed = await CountAsync(
            dataSource,
            "number = $1 AND notes IS NOT NULL",
            NewOrders.Number
        );

        if (changed != 0)
        {
            throw new InvalidOperationException(
                $"{contender.Library} left {changed} updated rows after an update with a stale version: it does not check the version, or does not commit once."
            );
        }

        Console.WriteLine(
            $"// Verified: {contender.Library} checks the version: a stale row fails the whole update"
        );
    }

    private static async Task ExpectRowsAsync(
        Contender contender,
        NpgsqlDataSource dataSource,
        Order[] orders,
        string expected,
        string operation
    )
    {
        var ids = orders.Select(order => order.Id.Value).ToArray();

        await using var command = dataSource.CreateCommand(
            """
            SELECT concat_ws('|', number, status, coalesce(notes, '∅'), coalesce(placed_at::text, '∅'),
                             version::text, total_amount::text, total_currency, coalesce(customer_id::text, '∅')),
                   count(*)
            FROM orders WHERE id = ANY($1) GROUP BY 1
            """
        );

        command.Parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = ids });

        await using var reader = await command.ExecuteReaderAsync();

        var groups = new List<(string Row, long Rows)>();

        while (await reader.ReadAsync())
        {
            groups.Add((reader.GetString(0), reader.GetInt64(1)));
        }

        if (groups.Count != 1 || groups[0].Row != expected || groups[0].Rows != orders.Length)
        {
            throw new InvalidOperationException(
                $"{contender.Library} stored, by {operation}, {string.Join("; ", groups.Select(group => $"{group.Rows} x '{group.Row}'"))} "
                    + $"(expected {orders.Length} x '{expected}')."
            );
        }
    }

    private static async Task ExpectFailureAsync(
        Contender contender,
        string operation,
        Func<Task> run
    )
    {
        try
        {
            await run();
        }
        catch (Exception)
        {
            return;
        }

        throw new InvalidOperationException(
            $"{contender.Library} did not fail an {operation} that must fail."
        );
    }

    private static async Task<long> CountAsync(
        NpgsqlDataSource dataSource,
        string where,
        string number
    )
    {
        await using var command = dataSource.CreateCommand(
            $"SELECT count(*) FROM orders WHERE {where}"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = number });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static Order Duplicate(Order order) =>
        new(order.Id, order.Number, Money.From(99.9m, CurrencyCode.From("BRL")));

    private static IReadOnlyList<Contender> ContendersOf(OrderStores stores)
    {
        var torpor = stores.TorporWrites;
        var nhibernate = stores.NHibernateWrites;

        return
        [
            new(
                "Torpor, Add and Flush (baseline)",
                torpor.AddAndFlushAsync,
                torpor.LoadAndChangeAsync,
                0
            ),
            new(
                "Torpor stateless, one statement per order",
                torpor.InsertEachAsync,
                Changed(torpor.UpdateEachAsync),
                0
            ),
            new(
                "Torpor stateless, multiple",
                torpor.InsertManyAsync,
                Changed(torpor.UpdateManyAsync),
                0
            ),
            new("NHibernate stateless", nhibernate.InsertAsync, Changed(nhibernate.UpdateAsync), 1),
            new(
                "NHibernate stateless, batched",
                nhibernate.InsertBatchedAsync,
                Changed(nhibernate.UpdateBatchedAsync),
                1
            ),
        ];
    }

    /// <summary>The preparation of a stateless update: the orders change in memory, and the write is what runs.</summary>
    private static Func<IReadOnlyList<Order>, Task<Func<Task>>> Changed(
        Func<IReadOnlyList<Order>, Task> update
    ) =>
        orders =>
        {
            foreach (var order in orders)
            {
                order.Annotate(OrderNotes.Next(order.Notes));
            }

            return Task.FromResult<Func<Task>>(() => update(orders));
        };

    private sealed record Contender(
        string Library,
        Func<IReadOnlyList<Order>, Task> Insert,
        Func<IReadOnlyList<Order>, Task<Func<Task>>> PrepareUpdate,
        int InsertedVersion
    );
}
