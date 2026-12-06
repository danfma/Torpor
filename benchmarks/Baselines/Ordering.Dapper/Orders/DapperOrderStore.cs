using System.Collections.Generic;
using System.Threading.Tasks;
using Dapper;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;

namespace Ordering.Dapper.Orders;

/// <summary>
/// The benchmark operations with classic Dapper: reflection and IL emit at run time, cached per
/// statement. <see cref="DapperAotOrderStore"/> has the same bodies; Dapper.AOT rewrites a call only
/// inside a scope marked <c>[DapperAot]</c>, so the two cannot share them.
/// </summary>
[DapperAot(false)]
public sealed class DapperOrderStore(NpgsqlDataSource dataSource)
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

    /// <summary>
    /// <see cref="AnnotateAsync"/> with the statements Torpor's flush sends: the read outside any
    /// transaction, then the <c>UPDATE</c> inside an explicit transaction that ends with a
    /// <c>COMMIT</c>. The control experiment for the cost of Torpor's implicit transaction.
    /// </summary>
    public async Task AnnotateInTransactionAsync(OrderId id)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        var row = await connection.QueryFirstAsync<OrderRow>(
            OrderSql.SelectById,
            new { Id = id.Value }
        );

        var order = OrderRestoration.Restore(row);

        order.Annotate(OrderNotes.Next(order.Notes));

        await using var transaction = await connection.BeginTransactionAsync();

        await connection.ExecuteAsync(
            OrderSql.UpdateNotes,
            new { order.Notes, Id = id.Value },
            transaction
        );

        await transaction.CommitAsync();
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
