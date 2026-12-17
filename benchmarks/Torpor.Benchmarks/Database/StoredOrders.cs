using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Hydration;

namespace Torpor.Benchmarks.Database;

/// <summary>
/// Stores orders the application built, as they stand and in every column, outside any measurement:
/// the rows the stateless update benchmarks change, each at the version its instance holds. It is
/// the COPY of <see cref="SeedOrders"/>, with the status as the text the sample stores.
/// </summary>
public static class StoredOrders
{
    public static async Task InsertAsync(string connectionString, IEnumerable<Order> orders)
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var writer = await connection.BeginBinaryImportAsync(SeedOrders.CopyStatement);

        foreach (var order in orders)
        {
            await SeedOrders.WriteRowAsync(
                writer,
                order.Id.Value,
                order.Number.Value,
                OrderStatusConverter.ToProvider(order.Status),
                order.Notes,
                order.PlacedAt,
                order.Version,
                order.Total.Amount,
                order.Total.Currency.Value,
                order.CustomerId?.Value
            );
        }

        await writer.CompleteAsync();
    }
}
