using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Ordering.Domain.Orders;

namespace Torpor.Benchmarks.Database;

/// <summary>
/// Stores orders the application built, as they stand, with binary COPY, outside any measurement:
/// the rows the stateless update benchmarks change, each at the version its instance holds.
/// </summary>
public static class StoredOrders
{
    public static async Task InsertAsync(string connectionString, IEnumerable<Order> orders)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var connection = await dataSource.OpenConnectionAsync();

        await using var writer = await connection.BeginBinaryImportAsync(
            "COPY orders (id, number, status, notes, placed_at, version, total_amount, total_currency) FROM STDIN (FORMAT BINARY)"
        );

        foreach (var order in orders)
        {
            await writer.StartRowAsync();
            await writer.WriteAsync(order.Id.Value, NpgsqlDbType.Uuid);
            await writer.WriteAsync(order.Number.Value, NpgsqlDbType.Text);
            await writer.WriteAsync(StatusOf(order), NpgsqlDbType.Text);
            await writer.WriteAsync(order.Notes, NpgsqlDbType.Text);
            await writer.WriteAsync(order.PlacedAt, NpgsqlDbType.TimestampTz);
            await writer.WriteAsync(order.Version, NpgsqlDbType.Integer);
            await writer.WriteAsync(order.Total.Amount, NpgsqlDbType.Numeric);
            await writer.WriteAsync(order.Total.Currency.Value, NpgsqlDbType.Text);
        }

        await writer.CompleteAsync();
    }

    private static string StatusOf(Order order) =>
        order.Status switch
        {
            OrderStatus.Draft => "draft",
            OrderStatus.Placed => "placed",
            _ => throw new ArgumentOutOfRangeException(
                nameof(order),
                order.Status,
                "Unknown status."
            ),
        };
}
