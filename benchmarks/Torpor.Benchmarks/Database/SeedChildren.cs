using System;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;

namespace Torpor.Benchmarks.Database;

/// <summary>
/// The rows the parent-and-children benchmarks read, on top of <see cref="SeedOrders"/>, with every
/// identifier recomputable in each process. Orders 1 to 100 own <see cref="SmallLines"/> lines each,
/// orders 101 to 200 own <see cref="LargeLines"/> lines each (a one-to-many). Orders 201 to 300 point
/// to ten customers (ten orders per customer) and orders 301 to 400 to one hundred customers (a
/// many-to-one, K distinct parents). The rows the earlier notes write (500, 601 and on) keep a null
/// customer and no line, and so do the rows the in-memory benchmarks load
/// (<see cref="SeedOrders.FirstChildlessRow"/>).
/// </summary>
public static class SeedChildren
{
    /// <summary>The lines of each order in the small group (orders 1 to 100).</summary>
    public const int SmallLines = 10;

    /// <summary>The lines of each order in the large group (orders 101 to 200).</summary>
    public const int LargeLines = 100;

    /// <summary>The row number of the first order of the large group.</summary>
    public const int FirstLargeRow = 101;

    /// <summary>The row number of the first order that shares customers, ten orders per customer.</summary>
    public const int FirstSharedCustomerRow = 201;

    /// <summary>The row number of the first order with a customer of its own (one hundred orders, one hundred customers).</summary>
    public const int FirstOwnCustomerRow = 301;

    /// <summary>The number of seeded customers the orders point to.</summary>
    public const int Customers = 100;

    /// <summary>
    /// The number of seeded customers: the first <see cref="Customers"/> are linked to orders, the
    /// rest only fill the clean-flush benchmark's sessions of customers.
    /// </summary>
    public const int SeededCustomers = 1_000;

    /// <summary>Gets the identifier of the customer with the given number (1-based).</summary>
    public static CustomerId CustomerIdAt(int number) =>
        CustomerId.From(new Guid($"00000000-0000-4000-a000-{number:D12}"));

    /// <summary>Gets the identifier of a line, from its order's row and its own position (1-based).</summary>
    public static Guid LineIdAt(int orderRow, int position) =>
        new($"00000000-0000-4000-9000-{orderRow:D6}{position:D6}");

    /// <summary>Gets the number of lines the order in the given row owns; zero outside the groups.</summary>
    public static int LinesOf(int orderRow) =>
        orderRow switch
        {
            >= 1 and < FirstLargeRow => SmallLines,
            >= FirstLargeRow and < FirstSharedCustomerRow => LargeLines,
            _ => 0,
        };

    /// <summary>Gets the number of the customer the order in the given row belongs to; zero for none.</summary>
    public static int CustomerOf(int orderRow) =>
        orderRow switch
        {
            >= FirstSharedCustomerRow and < FirstOwnCustomerRow => (
                (orderRow - FirstSharedCustomerRow) / 10
            ) + 1,
            >= FirstOwnCustomerRow and < FirstOwnCustomerRow + Customers => orderRow
                - FirstOwnCustomerRow
                + 1,
            _ => 0,
        };

    /// <summary>Inserts the customers, links the orders to them, and inserts the lines; the orders exist already.</summary>
    public static async Task InsertAsync(NpgsqlConnection connection)
    {
        await InsertCustomersAsync(connection);
        await LinkOrdersAsync(connection);
        await InsertLinesAsync(connection);
    }

    private static async Task InsertCustomersAsync(NpgsqlConnection connection)
    {
        await using var writer = await connection.BeginBinaryImportAsync(
            "COPY customers (id, name) FROM STDIN (FORMAT BINARY)"
        );

        for (var number = 1; number <= SeededCustomers; number++)
        {
            await writer.StartRowAsync();
            await writer.WriteAsync(CustomerIdAt(number).Value, NpgsqlDbType.Uuid);
            await writer.WriteAsync($"Customer {number:D3}", NpgsqlDbType.Text);
        }

        await writer.CompleteAsync();
    }

    private static async Task LinkOrdersAsync(NpgsqlConnection connection)
    {
        for (var row = FirstSharedCustomerRow; row < FirstOwnCustomerRow + Customers; row++)
        {
            await using var update = new NpgsqlCommand(
                "UPDATE orders SET customer_id = $1 WHERE id = $2",
                connection
            );

            update.Parameters.Add(
                new NpgsqlParameter<Guid> { TypedValue = CustomerIdAt(CustomerOf(row)).Value }
            );

            update.Parameters.Add(
                new NpgsqlParameter<Guid> { TypedValue = SeedOrders.IdAt(row).Value }
            );
            await update.ExecuteNonQueryAsync();
        }
    }

    private static async Task InsertLinesAsync(NpgsqlConnection connection)
    {
        await using var writer = await connection.BeginBinaryImportAsync(
            "COPY order_lines (id, description, quantity, order_id) FROM STDIN (FORMAT BINARY)"
        );

        for (var row = 1; row < FirstSharedCustomerRow; row++)
        {
            for (var position = 1; position <= LinesOf(row); position++)
            {
                await writer.StartRowAsync();
                await writer.WriteAsync(LineIdAt(row, position), NpgsqlDbType.Uuid);
                await writer.WriteAsync($"Line {position:D3} of {row:D3}", NpgsqlDbType.Text);
                await writer.WriteAsync(position, NpgsqlDbType.Integer);
                await writer.WriteAsync(SeedOrders.IdAt(row).Value, NpgsqlDbType.Uuid);
            }
        }

        await writer.CompleteAsync();
    }
}
