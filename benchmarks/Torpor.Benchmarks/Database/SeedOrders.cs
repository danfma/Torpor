using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Ordering.Domain.Orders;

namespace Torpor.Benchmarks.Database;

/// <summary>
/// The seeded rows, with identifiers every process can recompute: BenchmarkDotNet runs each
/// benchmark in its own process, so they are derived from the row number, never stored.
/// </summary>
public static class SeedOrders
{
    /// <summary>
    /// The number of seeded rows: the 400 rows <see cref="SeedChildren"/> gives lines or a customer,
    /// then the 1,000 rows from <see cref="FirstChildlessRow"/> on, which the in-memory benchmarks
    /// load.
    /// </summary>
    public const int Count = FirstChildlessRow - 1 + 1_000;

    /// <summary>The row number of the order every get-by-id reads.</summary>
    public const int ReadRow = 1;

    /// <summary>The row number of the order every load-modify-flush and unchanged flush loads.</summary>
    public const int WrittenRow = 500;

    /// <summary>
    /// The row number of the first order the flush-many benchmarks change; they change at most 100
    /// rows from there, apart from the rows every other benchmark writes.
    /// </summary>
    public const int FirstFlushedRow = 601;

    /// <summary>
    /// The row number of the first order the implicit-transaction benchmarks change; they change
    /// at most 100 rows from there, apart from the rows every other benchmark writes.
    /// </summary>
    public const int FirstBatchedRow = 801;

    /// <summary>
    /// The row number of the first of the 1,000 orders with no line and no customer, which the
    /// benchmarks that only track orders in memory (the clean flush, the cascade pass, the
    /// checked-write lookahead) load: a null customer key, as when note 0009 measured them. Other
    /// benchmarks write some of these rows, which changes nothing the in-memory ones read.
    /// </summary>
    public const int FirstChildlessRow = SeedChildren.FirstOwnCustomerRow + SeedChildren.Customers;

    /// <summary>The notes of every seeded row.</summary>
    public const string Notes = "Seeded order";

    /// <summary>The status every seeded row stores (placed).</summary>
    public const string Status = "placed";

    /// <summary>The currency of every seeded row's total.</summary>
    public const string Currency = "BRL";

    /// <summary>The version of every seeded row.</summary>
    public const int Version = 1;

    /// <summary>The time every seeded order was placed.</summary>
    public static readonly DateTimeOffset PlacedAt = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Gets the order number of the row with the given number (1-based).</summary>
    public static string NumberAt(int row) => $"2026-{row:D6}";

    /// <summary>Gets the total amount of the row with the given number (1-based).</summary>
    public static decimal AmountAt(int row) => 99.90m + row;

    /// <summary>Gets the identifier of the row with the given number (1-based).</summary>
    public static OrderId IdAt(int row) =>
        OrderId.From(new Guid($"00000000-0000-4000-8000-{row:D12}"));

    /// <summary>Gets the identifiers of the first <paramref name="count"/> rows.</summary>
    public static IReadOnlyList<OrderId> FirstIds(int count)
    {
        var ids = new OrderId[count];

        for (var row = 1; row <= count; row++)
        {
            ids[row - 1] = IdAt(row);
        }

        return ids;
    }

    /// <summary>
    /// Gets the identifiers of <paramref name="count"/> rows from <paramref name="firstRow"/> on.
    /// </summary>
    public static IReadOnlyList<OrderId> IdsFrom(int firstRow, int count)
    {
        var ids = new OrderId[count];

        for (var index = 0; index < count; index++)
        {
            ids[index] = IdAt(firstRow + index);
        }

        return ids;
    }

    /// <summary>The binary COPY of the <c>orders</c> rows: the seed's, and the rows other benchmarks store.</summary>
    public const string CopyStatement =
        "COPY orders (id, number, status, notes, placed_at, version, total_amount, total_currency, customer_id) FROM STDIN (FORMAT BINARY)";

    /// <summary>
    /// Inserts every row with binary COPY. Each row is a placed order with notes, so hydration reads
    /// every column, including the nullable ones, with a value.
    /// </summary>
    public static async Task InsertAsync(NpgsqlConnection connection)
    {
        await using var writer = await connection.BeginBinaryImportAsync(CopyStatement);

        for (var row = 1; row <= Count; row++)
        {
            await WriteRowAsync(
                writer,
                IdAt(row).Value,
                NumberAt(row),
                Status,
                Notes,
                PlacedAt,
                Version,
                AmountAt(row),
                Currency,
                customer: null
            );
        }

        await writer.CompleteAsync();
    }

    /// <summary>Writes one row of <see cref="CopyStatement"/>, each column as the table declares it.</summary>
    public static async Task WriteRowAsync(
        NpgsqlBinaryImporter writer,
        Guid id,
        string number,
        string status,
        string? notes,
        DateTimeOffset? placedAt,
        int version,
        decimal amount,
        string currency,
        Guid? customer
    )
    {
        await writer.StartRowAsync();
        await writer.WriteAsync(id, NpgsqlDbType.Uuid);
        await writer.WriteAsync(number, NpgsqlDbType.Text);
        await writer.WriteAsync(status, NpgsqlDbType.Text);

        if (notes is null)
        {
            await writer.WriteNullAsync();
        }
        else
        {
            await writer.WriteAsync(notes, NpgsqlDbType.Text);
        }

        if (placedAt is null)
        {
            await writer.WriteNullAsync();
        }
        else
        {
            await writer.WriteAsync(placedAt.Value, NpgsqlDbType.TimestampTz);
        }

        await writer.WriteAsync(version, NpgsqlDbType.Integer);
        await writer.WriteAsync(amount, NpgsqlDbType.Numeric);
        await writer.WriteAsync(currency, NpgsqlDbType.Text);

        if (customer is null)
        {
            await writer.WriteNullAsync();
        }
        else
        {
            await writer.WriteAsync(customer.Value, NpgsqlDbType.Uuid);
        }
    }
}
