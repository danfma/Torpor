using System.Collections.Generic;
using System.Threading.Tasks;
using Dapper;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;

namespace Ordering.Dapper.Orders;

/// <summary>
/// The benchmark operations with Dapper.AOT: the same Dapper calls as <see cref="DapperOrderStore"/>,
/// rewritten at build time into generated code (interceptors), with no reflection or IL emit. The
/// bodies are duplicated because Dapper.AOT rewrites only the calls inside a <c>[DapperAot]</c> scope.
/// </summary>
[DapperAot(true)]
public sealed class DapperAotOrderStore(NpgsqlDataSource dataSource)
{
    public async Task<Order?> FindAsync(OrderId id)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        var row = await connection.QueryFirstOrDefaultAsync<OrderRow>(
            OrderSql.SelectById,
            new { Id = id.Value }
        );

        return row is null ? null : OrderRestoration.Restore(row);
    }

    public async Task<int> FindManyAsync(IReadOnlyList<OrderId> ids)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        var found = 0;

        foreach (var id in ids)
        {
            var row = await connection.QueryFirstOrDefaultAsync<OrderRow>(
                OrderSql.SelectById,
                new { Id = id.Value }
            );

            if (row is not null)
            {
                OrderRestoration.Restore(row);
                found++;
            }
        }

        return found;
    }

    public async Task AnnotateAsync(OrderId id)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        var row = await connection.QueryFirstAsync<OrderRow>(
            OrderSql.SelectById,
            new { Id = id.Value }
        );

        var order = OrderRestoration.Restore(row);

        order.Annotate(OrderNotes.Next(order.Notes));

        await connection.ExecuteAsync(OrderSql.UpdateNotes, new { order.Notes, Id = id.Value });
    }

    // Dapper has no unit of work: the code that loaded the order knows it did not change it, so
    // it writes nothing. This is the load alone.
    public async Task LoadUnchangedAsync(OrderId id)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        var row = await connection.QueryFirstAsync<OrderRow>(
            OrderSql.SelectById,
            new { Id = id.Value }
        );

        OrderRestoration.Restore(row);
    }

    public async Task<int> VersionAsync(OrderId id)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        return await connection.QuerySingleAsync<int>(
            OrderSql.SelectVersion,
            new { Id = id.Value }
        );
    }

    public async Task<int> StampNotesAsync(OrderId id)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        return await connection.ExecuteAsync(
            OrderSql.UpdateNotes,
            new { Notes = OrderNotes.Stamped, Id = id.Value }
        );
    }
}
