using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.Loading;

namespace Torpor.Benchmarks.Contenders;

/// <summary>
/// Checks once, before anything is measured, that the contenders of the stateless write benchmarks
/// (ADR-0033) do the work each says it does, on the same rows. PostgreSQL is the judge, and the host
/// runs this only when the run selects these benchmarks. For every contender, over the same orders
/// (each pointing to a customer): an insert stores the same row in every column, read back whole; a
/// failing last statement leaves nothing of the earlier ones and fails with a unique violation
/// (<c>23505</c>), so the call commits once; an update sends one <c>UPDATE</c> per order (counted by
/// <see cref="UpdateAudit"/>) after the stored rows were changed by SQL in every column but the key
/// and the version, and the row read back shows what the call sent: the contenders with no snapshot
/// restore every column, the tracked session leaves the ones it did not change; in the
/// load-change-and-update cycle every contender sends 1 statement besides the <c>UPDATE</c>s
/// (non-<c>UPDATE</c> count via <see cref="StatementCounter"/> for Torpor and
/// <c>QueryExecutionCount</c> for NHibernate) and writes every updated row in one PostgreSQL
/// transaction (one distinct <c>xmin</c>); and an update
/// after another writer moved one row's version on fails with the library's stale exception and
/// changes none. The count crosses NHibernate's batch size. For the updates, NHibernate's own count
/// of the statements it prepared shows that its batched contender sends them in batches and its other
/// one one by one. Nothing here shows that NHibernate batches its inserts (it prepares one
/// statement either way), or how Torpor groups its writes (its unit tests do).
/// It leaves the table vacuumed, since it writes tens of thousands of rows the other benchmarks
/// read past.
/// </summary>
public static class StatelessWriteVerification
{
    private const int NHibernateBatchSize = Hibernate.NHibernateOrderWrites.BatchSize;
    private const int Count = NHibernateBatchSize + 200;

    private const string Nothing = "∅";
    private const string UniqueViolation = "23505";

    // The columns the row is read back in, as text: number, status, notes, placed_at, version,
    // total_amount, total_currency, customer_id.
    private const string Fingerprint = """
        concat_ws('|', number, status, coalesce(notes, '∅'),
                  coalesce(to_char(placed_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS'), '∅'),
                  version::text, total_amount::text, total_currency, coalesce(customer_id::text, '∅'))
        """;

    // What the SQL does to a stored row before an update: every column but the key and the version.
    private const string TamperedNumber = "bench-insert-tampered";
    private const string TamperedPlacedAt = "2026-01-02T03:04:05";

    private static readonly string Customer = SeedChildren.CustomerIdAt(1).Value.ToString();

    // The row of an update that sent every updatable column, and of one that sent only the notes and
    // the version, over a row the SQL changed.
    private static readonly string Updated =
        $"{NewOrders.Number}|draft|{OrderNotes.First}|{Nothing}|1|99.9|BRL|{Customer}";

    private static readonly string UpdatedOverTheTamperedRow =
        $"{TamperedNumber}|placed|{OrderNotes.First}|{TamperedPlacedAt}|1|1.5|USD|{Nothing}";

    public static async Task RunAsync(string connectionString)
    {
        var statements = new StatementCounter();
        using var stores = new OrderStores(connectionString);

        stores.OpenTorpor(statements);
        stores.OpenNHibernateStateless(generateStatistics: true);
        stores.OpenNHibernateStatelessBatched(generateStatistics: true);

        var contenders = ContendersOf(stores, statements);

        await using var dataSource = NpgsqlDataSource.Create(connectionString);

        try
        {
            foreach (var contender in contenders)
            {
                if (contender.Insert is null)
                {
                    continue;
                }

                await VerifyInsertAsync(contender, dataSource, connectionString);
                await VerifyInsertIsAllOrNothingAsync(contender, dataSource, connectionString);
            }

            await using (var audit = await UpdateAudit.StartAsync(connectionString))
            {
                foreach (var contender in contenders)
                {
                    await VerifyUpdateAsync(contender, dataSource, connectionString, audit);
                    await VerifyLoadAndUpdateAsync(contender, dataSource, connectionString, audit);
                    await VerifyUpdateChecksTheVersionAsync(
                        contender,
                        dataSource,
                        connectionString
                    );
                }
            }
        }
        finally
        {
            BenchmarkDatabase.DeleteInsertedOrders(connectionString);
            await using (
                var tampered = dataSource.CreateCommand("DELETE FROM orders WHERE number = $1")
            )
            {
                tampered.Parameters.Add(
                    new NpgsqlParameter<string> { TypedValue = TamperedNumber }
                );

                await tampered.ExecuteNonQueryAsync();
            }

            BenchmarkDatabase.VacuumOrders(connectionString);
        }
    }

    private static async Task VerifyInsertAsync(
        Contender contender,
        NpgsqlDataSource dataSource,
        string connectionString
    )
    {
        BenchmarkDatabase.DeleteInsertedOrders(connectionString);

        var orders = OrdersWithACustomer(Count);

        await contender.Insert!(orders);

        await ExpectRowsAsync(
            contender,
            dataSource,
            orders,
            $"{NewOrders.Number}|draft|{Nothing}|{Nothing}|{contender.InsertedVersion}|99.9|BRL|{Customer}",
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

        var existing = OrdersWithACustomer(1);

        await StoredOrders.InsertAsync(connectionString, existing);

        // The last order has the identifier of the stored one: its statement is the one that fails.
        var orders = OrdersWithACustomer(Count - 1).Append(Duplicate(existing[0])).ToArray();

        await ExpectFailureAsync(
            contender,
            "an insert whose last statement repeats a key",
            () => contender.Insert!(orders),
            IsUniqueViolation
        );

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

        var orders = OrdersWithACustomer(Count);

        await StoredOrders.InsertAsync(connectionString, orders);
        await TamperAsync(dataSource, orders);

        var run = await contender.PrepareUpdate(orders);
        var prepared = contender.Prepared();
        var updates = await audit.CountAsync(run);

        ExpectBatching(contender, contender.Prepared() - prepared, "an update");

        var expectedUpdates = contender.ExpectedUpdates ?? Count;

        if (updates != expectedUpdates)
        {
            throw new InvalidOperationException(
                $"{contender.Library} sent {updates} UPDATE statement(s) for {Count} changed orders (expected {expectedUpdates})."
            );
        }

        await ExpectRowsAsync(
            contender,
            dataSource,
            orders,
            contender.SendsEveryColumn ? Updated : UpdatedOverTheTamperedRow,
            "an update"
        );

        Console.WriteLine(
            $"// Verified: {contender.Library} sends {updates} UPDATE(s) that write {(contender.SendsEveryColumn ? "every updatable column" : "the changed columns")} and advance the version"
        );
    }

    private static async Task VerifyLoadAndUpdateAsync(
        Contender contender,
        NpgsqlDataSource dataSource,
        string connectionString,
        UpdateAudit audit
    )
    {
        BenchmarkDatabase.DeleteInsertedOrders(connectionString);

        var orders = OrdersWithACustomer(Count);

        await StoredOrders.InsertAsync(connectionString, orders);

        var number = OrderNumber.From(NewOrders.Number);
        var prepared = contender.Prepared();
        var nonUpdatesBefore = contender.ReadSelectsTotal();
        var updates = await audit.CountAsync(() => contender.LoadAndUpdate(number));
        var nonUpdates = contender.SelectsFrom(nonUpdatesBefore, updates);

        ExpectBatching(
            contender,
            contender.Prepared() - prepared - 1,
            "a load, change, and update"
        );

        if (nonUpdates != 1)
        {
            throw new InvalidOperationException(
                $"{contender.Library} sent {nonUpdates} statement(s) besides the UPDATEs for a load, change, and update (expected 1)."
            );
        }

        var expectedUpdates = contender.ExpectedUpdates ?? Count;

        if (updates != expectedUpdates)
        {
            throw new InvalidOperationException(
                $"{contender.Library} sent {updates} UPDATE statement(s) for {Count} loaded orders (expected {expectedUpdates})."
            );
        }

        await ExpectRowsAsync(contender, dataSource, orders, Updated, "a load, change, and update");
        await ExpectSingleTransactionAsync(
            contender,
            dataSource,
            orders,
            "a load, change, and update"
        );

        Console.WriteLine(
            $"// Verified: {contender.Library} loads {Count} orders in 1 statement besides the UPDATEs, changes them, and sends {updates} UPDATE(s) in 1 transaction"
        );
    }

    private static async Task VerifyUpdateChecksTheVersionAsync(
        Contender contender,
        NpgsqlDataSource dataSource,
        string connectionString
    )
    {
        BenchmarkDatabase.DeleteInsertedOrders(connectionString);

        var orders = OrdersWithACustomer(Count);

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

        await ExpectFailureAsync(contender, "an update of a stale row", run, failure =>
            contender.IsStaleForOrder(failure, orders[Count / 2].Id)
        );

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

    /// <summary>Changes, by SQL, every column of the stored orders an update can send but the key and the version.</summary>
    private static async Task TamperAsync(NpgsqlDataSource dataSource, Order[] orders)
    {
        await using var command = dataSource.CreateCommand(
            $"UPDATE orders SET number = '{TamperedNumber}', status = 'placed', placed_at = '{TamperedPlacedAt}Z', "
                + "total_amount = 1.5, total_currency = 'USD', customer_id = NULL WHERE id = ANY($1)"
        );

        command.Parameters.Add(
            new NpgsqlParameter<Guid[]> { TypedValue = [.. orders.Select(order => order.Id.Value)] }
        );

        await command.ExecuteNonQueryAsync();
    }

    // For an update NHibernate prepares a statement for each write it sends one by one and a few for
    // the batches it sends: the count it keeps tells which a contender did. Torpor's contenders keep
    // no such count.
    private static void ExpectBatching(Contender contender, long prepared, string operation)
    {
        switch (contender.Batches)
        {
            case Batching.Batched when prepared * 10 >= Count:
                throw new InvalidOperationException(
                    $"{contender.Library} prepared {prepared} statements for {Count} rows by {operation}: it does not send them in batches."
                );
            case Batching.OneByOne when prepared < Count:
                throw new InvalidOperationException(
                    $"{contender.Library} prepared {prepared} statements for {Count} rows by {operation}: it sends them in batches, and was to send them one by one."
                );
        }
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
            $"SELECT {Fingerprint}, count(*) FROM orders WHERE id = ANY($1) GROUP BY 1"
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

    private static async Task ExpectSingleTransactionAsync(
        Contender contender,
        NpgsqlDataSource dataSource,
        Order[] orders,
        string operation
    )
    {
        var ids = orders.Select(order => order.Id.Value).ToArray();

        await using var command = dataSource.CreateCommand(
            "SELECT count(DISTINCT xmin::text) FROM orders WHERE id = ANY($1)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = ids });

        var transactions = (long)(await command.ExecuteScalarAsync())!;

        if (transactions != 1)
        {
            throw new InvalidOperationException(
                $"{contender.Library} updated {orders.Length} orders by {operation} across {transactions} PostgreSQL transaction(s) (expected 1)."
            );
        }
    }

    // The exact failure: a different one (a refused statement, a null reference) would also stop the
    // write, and say nothing of what the check is for.
    private static async Task ExpectFailureAsync(
        Contender contender,
        string operation,
        Func<Task> run,
        Func<Exception, bool> isExpected
    )
    {
        try
        {
            await run();
        }
        catch (Exception failure) when (isExpected(failure))
        {
            return;
        }
        catch (Exception failure)
        {
            throw new InvalidOperationException(
                $"{contender.Library} failed {operation} with {failure.GetType().FullName}: {failure.Message}",
                failure
            );
        }

        throw new InvalidOperationException($"{contender.Library} did not fail {operation}.");
    }

    private static bool IsUniqueViolation(Exception failure) =>
        failure is PostgresException { SqlState: UniqueViolation }
        || (failure.InnerException is { } inner && IsUniqueViolation(inner));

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

    /// <summary>New orders that point to a seeded customer, so a write that leaves out the customer's column shows.</summary>
    private static Order[] OrdersWithACustomer(int count)
    {
        var orders = NewOrders.Create(count);

        foreach (var order in orders)
        {
            order.PlaceFor(SeedChildren.CustomerIdAt(1));
        }

        return orders;
    }

    private static Order Duplicate(Order order)
    {
        var duplicate = new Order(
            order.Id,
            order.Number,
            Money.From(99.9m, CurrencyCode.From("BRL"))
        );

        duplicate.PlaceFor(SeedChildren.CustomerIdAt(1));

        return duplicate;
    }

    private static IReadOnlyList<Contender> ContendersOf(
        OrderStores stores,
        StatementCounter statements
    )
    {
        var torpor = stores.TorporWrites;

        return
        [
            new(
                "Torpor, Add and Flush (baseline)",
                torpor.AddAndFlushAsync,
                torpor.LoadAndChangeAsync,
                torpor.LoadChangeAndFlushAsync,
                InsertedVersion: 0,
                SendsEveryColumn: false,
                IsStale: IsTorporStale,
                SelectsTotal: () => statements.Statements,
                SelectsDeltaIncludesUpdates: true
            ),
            new(
                "Torpor stateless, one statement per order",
                torpor.InsertEachAsync,
                Changed(torpor.UpdateEachAsync),
                torpor.LoadChangeAndUpdateEachAsync,
                InsertedVersion: 0,
                SendsEveryColumn: true,
                IsStale: IsTorporStale,
                SelectsTotal: () => statements.Statements,
                SelectsDeltaIncludesUpdates: true
            ),
            new(
                "Torpor stateless, multiple",
                torpor.InsertManyAsync,
                Changed(torpor.UpdateManyAsync),
                torpor.LoadChangeAndUpdateManyAsync,
                InsertedVersion: 0,
                SendsEveryColumn: true,
                IsStale: IsTorporStale,
                SelectsTotal: () => statements.Statements,
                SelectsDeltaIncludesUpdates: true
            ),
            new(
                "Torpor stateless, unnest (spike)",
                null,
                Changed(torpor.UpdateUnnestAsync),
                torpor.LoadChangeAndUpdateUnnestAsync,
                InsertedVersion: 0,
                SendsEveryColumn: true,
                IsStale: (failure, expectedId) =>
                    failure is Torpor.Sessions.StaleObjectStateException stale
                    && stale.EntityType == typeof(Order)
                    && stale.Identifier.Equals(expectedId),
                ExpectedUpdates: 1,
                SelectsTotal: () => statements.Statements,
                SelectsDeltaIncludesUpdates: true
            ),
            NHibernate("NHibernate stateless", stores.NHibernateStateless, Batching.OneByOne),
            NHibernate(
                "NHibernate stateless, batched",
                stores.NHibernateStatelessBatched,
                Batching.Batched
            ),
        ];
    }

    // NHibernate seeds a version it manages itself (1) where Torpor inserts the one the instance
    // holds (0): the same column, written once.
    private static Contender NHibernate(
        string library,
        Hibernate.NHibernateOrderWrites writes,
        Batching batches
    ) =>
        new(
            library,
            writes.InsertAsync,
            Changed(writes.UpdateAsync),
            writes.LoadChangeAndUpdateAsync,
            InsertedVersion: 1,
            SendsEveryColumn: true,
            IsStale: (failure, _) => failure is NHibernate.StaleStateException,
            Batches: batches,
            PreparedStatements: () => writes.PreparedStatements,
            SelectsTotal: () => writes.ExecutedQueries,
            SelectsDeltaIncludesUpdates: false
        );

    private static bool IsTorporStale(Exception failure, OrderId _) =>
        failure is Torpor.Sessions.StaleObjectStateException;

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
        Func<IReadOnlyList<Order>, Task>? Insert,
        Func<IReadOnlyList<Order>, Task<Func<Task>>> PrepareUpdate,
        Func<OrderNumber, Task> LoadAndUpdate,
        int InsertedVersion,
        bool SendsEveryColumn,
        Func<Exception, OrderId, bool> IsStale,
        int? ExpectedUpdates = null,
        Batching Batches = Batching.Unchecked,
        Func<long>? PreparedStatements = null,
        Func<long>? SelectsTotal = null,
        bool SelectsDeltaIncludesUpdates = false
    )
    {
        public bool IsStaleForOrder(Exception failure, OrderId expectedId) =>
            IsStale(failure, expectedId);

        public long Prepared() => PreparedStatements?.Invoke() ?? 0;

        public long ReadSelectsTotal() => SelectsTotal?.Invoke() ?? 0;

        public long SelectsFrom(long before, long updates)
        {
            var delta = ReadSelectsTotal() - before;

            return SelectsDeltaIncludesUpdates ? delta - updates : delta;
        }
    }

    private enum Batching
    {
        Unchecked,
        OneByOne,
        Batched,
    }
}
