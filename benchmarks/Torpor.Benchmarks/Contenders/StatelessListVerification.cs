using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Ordering.Domain.Orders;
using Ordering.Domain.Orders.Reading;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.EndToEnd;
using Torpor.Benchmarks.Hydration;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Contenders;

/// <summary>
/// Checks once, before anything is measured, that every contender of
/// <see cref="StatelessListBenchmarks"/> (<c>Tracked</c>, <c>ReadOnly</c>, <c>Stateless</c>, and
/// <c>Dto</c>) reads the exact same 1,000 rows from PostgreSQL in order, and that a stateless
/// order's detached collection still rejects enumeration. Run by the host only when the filter
/// selects <see cref="StatelessListBenchmarks"/>.
/// </summary>
public static class StatelessListVerification
{
    public static async Task RunAsync(string connectionString)
    {
        var ids = SeedOrders.IdsFrom(
            SeedOrders.FirstChildlessRow,
            StatelessListBenchmarks.RowCount
        );
        var keys = ids.Select(id => id.Value).ToArray();

        var expected = await ReadExpectedAsync(connectionString, keys);

        if (expected.Count != ids.Count || !expected.Select(row => row.Id).SequenceEqual(keys))
        {
            throw new InvalidOperationException(
                $"Plain PostgreSQL returned {expected.Count} row(s) for StatelessListBenchmarks (expected {ids.Count} in order)."
            );
        }

        using var listings = new TorporOrderListings(connectionString);
        var idArray = ids.ToArray();

        var tracked = await listings.ListTrackedAsync(idArray);
        var readOnly = await listings.ListReadOnlyAsync(idArray);
        var stateless = await listings.ListStatelessAsync(idArray);
        var summaries = await listings.ListDtoAsync(keys);

        VerifyOrders("Tracked", tracked, expected);
        VerifyOrders("ReadOnly", readOnly, expected);
        VerifyOrders("Stateless", stateless, expected);
        VerifyDtos(summaries, expected);
        VerifyDetachedCollection(stateless[0]);

        Console.WriteLine(
            $"// Verified: StatelessListBenchmarks contenders all read {expected.Count} identical rows in order"
        );
    }

    private static void VerifyOrders(
        string contender,
        IList<Order> actual,
        IReadOnlyList<ExpectedRow> expected
    )
    {
        if (actual.Count != expected.Count)
        {
            throw new InvalidOperationException(
                $"{contender} returned {actual.Count} row(s) (expected {expected.Count})."
            );
        }

        for (var index = 0; index < expected.Count; index++)
        {
            var row = expected[index];
            var order = actual[index];

            if (
                order.Id.Value != row.Id
                || order.Number.Value != row.Number
                || OrderStatusConverter.ToProvider(order.Status) != row.Status
                || order.Notes != row.Notes
                || order.PlacedAt != row.PlacedAt
                || order.Version != row.Version
                || order.Total.Amount != row.TotalAmount
                || order.Total.Currency.Value != row.TotalCurrency
            )
            {
                throw new InvalidOperationException(
                    $"{contender} row {index} ({order.Id.Value}) did not match PostgreSQL row ({row.Id})."
                );
            }
        }
    }

    private static void VerifyDtos(IList<OrderSummary> actual, IReadOnlyList<ExpectedRow> expected)
    {
        if (actual.Count != expected.Count)
        {
            throw new InvalidOperationException(
                $"Dto returned {actual.Count} row(s) (expected {expected.Count})."
            );
        }

        for (var index = 0; index < expected.Count; index++)
        {
            var row = expected[index];
            var dto = actual[index];

            if (
                dto.Number.Value != row.Number
                || OrderStatusConverter.ToProvider(dto.Status) != row.Status
                || dto.Notes != row.Notes
                || dto.TotalAmount != row.TotalAmount
            )
            {
                throw new InvalidOperationException(
                    $"Dto row {index} ('{dto.Number.Value}') did not match PostgreSQL row ('{row.Number}')."
                );
            }
        }
    }

    private static void VerifyDetachedCollection(Order order)
    {
        try
        {
            _ = order.Lines.Count();
        }
        catch (LazyInitializationException)
        {
            return;
        }

        throw new InvalidOperationException(
            "Stateless order collection did not throw LazyInitializationException when enumerated."
        );
    }

    private static async Task<List<ExpectedRow>> ReadExpectedAsync(
        string connectionString,
        Guid[] keys
    )
    {
        await using var dataSource = NpgsqlDataSource.Create(connectionString);
        await using var command = dataSource.CreateCommand(
            "SELECT id, number, status, notes, placed_at, version, total_amount, total_currency "
                + "FROM orders WHERE id = ANY($1) ORDER BY id"
        );

        command.Parameters.Add(
            new NpgsqlParameter<Guid[]>
            {
                TypedValue = keys,
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
            }
        );

        var rows = new List<ExpectedRow>(keys.Length);

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            rows.Add(
                new ExpectedRow(
                    reader.GetGuid(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetFieldValue<DateTimeOffset>(4),
                    reader.GetInt32(5),
                    reader.GetDecimal(6),
                    reader.GetString(7)
                )
            );
        }

        return rows;
    }

    private sealed record ExpectedRow(
        Guid Id,
        string Number,
        string Status,
        string? Notes,
        DateTimeOffset? PlacedAt,
        int Version,
        decimal TotalAmount,
        string TotalCurrency
    );
}
