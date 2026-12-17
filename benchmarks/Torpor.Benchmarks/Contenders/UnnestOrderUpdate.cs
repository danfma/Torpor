using System;
using System.Buffers;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Ordering.Domain.Orders;
using Ordering.Persistence.Customers;
using Ordering.Persistence.Orders;
using Ordering.Persistence.Pricing;
using Torpor.Benchmarks.Hydration;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Contenders;

/// <summary>
/// Spike contender (branch <c>spike/unnest-update</c>, not for merge): replaces N checked
/// <c>UPDATE</c> statements in one <c>NpgsqlBatch</c> with a single PostgreSQL
/// <c>UPDATE ... FROM unnest(...) WITH ORDINALITY ... RETURNING v.ord</c> statement carrying 10
/// typed array parameters, detecting partial matches via a rented <c>ord</c> bitmap and rolling back
/// to throw <see cref="StaleObjectStateException"/> naming the first unmatched <see cref="Order"/>.
/// </summary>
public static class UnnestOrderUpdate
{
    private const string Sql = """
        UPDATE "orders" AS t
        SET
            "number" = v."number",
            "status" = v."status",
            "notes" = v."notes",
            "placed_at" = v."placed_at",
            "version" = v."next_version",
            "total_amount" = v."total_amount",
            "total_currency" = v."total_currency",
            "customer_id" = v."customer_id"
        FROM unnest(
            $1, $2, $3, $4, $5, $6, $7, $8, $9, $10
        ) WITH ORDINALITY AS v(
            "id",
            "number",
            "status",
            "notes",
            "placed_at",
            "next_version",
            "total_amount",
            "total_currency",
            "customer_id",
            "expected_version",
            "ord"
        )
        WHERE t."id" = v."id" AND t."version" = v."expected_version"
        RETURNING v."ord"
        """;

    public static async Task UpdateAsync(NpgsqlDataSource dataSource, IReadOnlyList<Order> orders)
    {
        if (orders.Count == 0)
        {
            return;
        }

        await using var connection = await dataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using var transaction = await connection
            .BeginTransactionAsync()
            .ConfigureAwait(false);

        await ExecuteInTransactionAsync(connection, transaction, orders).ConfigureAwait(false);
        await transaction.CommitAsync().ConfigureAwait(false);

        AdvanceVersions(orders);
    }

    public static async Task ExecuteInTransactionAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        IReadOnlyList<Order> orders
    )
    {
        var count = orders.Count;

        if (count == 0)
        {
            return;
        }

        var ids = new Guid[count];
        var numbers = new string[count];
        var statuses = new string[count];
        var notes = new string?[count];
        var placedAt = new DateTimeOffset?[count];
        var nextVersions = new int[count];
        var totalAmounts = new decimal[count];
        var totalCurrencies = new string[count];
        var customerIds = new Guid?[count];
        var expectedVersions = new int[count];

        for (var i = 0; i < count; i++)
        {
            var order = orders[i];
            var version = order.Version;

            ids[i] = OrderIdConverter.ToProvider(order.Id);
            numbers[i] = OrderNumberConverter.ToProvider(order.Number);
            statuses[i] = OrderStatusConverter.ToProvider(order.Status);
            notes[i] = order.Notes;
            placedAt[i] = order.PlacedAt;
            nextVersions[i] = checked(version + 1);
            totalAmounts[i] = order.Total.Amount;
            totalCurrencies[i] = CurrencyCodeConverter.ToProvider(order.Total.Currency);
            customerIds[i] = order.CustomerId is { } customerId
                ? CustomerIdConverter.ToProvider(customerId)
                : null;
            expectedVersions[i] = version;
        }

        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = Sql;

        command.Parameters.Add(
            new NpgsqlParameter<Guid[]>
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
                TypedValue = ids,
            }
        );
        command.Parameters.Add(
            new NpgsqlParameter<string[]>
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text,
                TypedValue = numbers,
            }
        );
        command.Parameters.Add(
            new NpgsqlParameter<string[]>
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text,
                TypedValue = statuses,
            }
        );
        command.Parameters.Add(
            new NpgsqlParameter<string?[]>
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text,
                TypedValue = notes,
            }
        );
        command.Parameters.Add(
            new NpgsqlParameter<DateTimeOffset?[]>
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz,
                TypedValue = placedAt,
            }
        );
        command.Parameters.Add(
            new NpgsqlParameter<int[]>
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer,
                TypedValue = nextVersions,
            }
        );
        command.Parameters.Add(
            new NpgsqlParameter<decimal[]>
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Numeric,
                TypedValue = totalAmounts,
            }
        );
        command.Parameters.Add(
            new NpgsqlParameter<string[]>
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text,
                TypedValue = totalCurrencies,
            }
        );
        command.Parameters.Add(
            new NpgsqlParameter<Guid?[]>
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Uuid,
                TypedValue = customerIds,
            }
        );
        command.Parameters.Add(
            new NpgsqlParameter<int[]>
            {
                NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer,
                TypedValue = expectedVersions,
            }
        );

        var matched = ArrayPool<byte>.Shared.Rent(count);
        matched.AsSpan(0, count).Clear();

        try
        {
            var matchedCount = 0;

            await using (var reader = await command.ExecuteReaderAsync().ConfigureAwait(false))
            {
                while (await reader.ReadAsync().ConfigureAwait(false))
                {
                    var index = checked((int)(reader.GetInt64(0) - 1));

                    matched[index] = 1;
                    matchedCount++;
                }
            }

            if (matchedCount < count)
            {
                for (var i = 0; i < count; i++)
                {
                    if (matched[i] == 0)
                    {
                        throw new StaleObjectStateException(typeof(Order), orders[i].Id);
                    }
                }
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(matched);
        }
    }

    public static void AdvanceVersions(IReadOnlyList<Order> orders) =>
        AdvanceAll<OrderPersistence, Order, OrderId, OrderSnapshot>(orders);

    private static void AdvanceAll<TPersistence, TEntity, TId, TSnapshot>(
        IReadOnlyList<TEntity> entities
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    {
        for (var i = 0; i < entities.Count; i++)
        {
            TPersistence.AdvanceVersion(entities[i]);
        }
    }
}
