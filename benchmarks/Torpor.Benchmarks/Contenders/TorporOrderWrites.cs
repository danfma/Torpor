using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Contenders;

/// <summary>
/// The write operations of the stateless benchmarks through Torpor's public session API (ADR-0033):
/// what writes N orders the application already holds, once by the unit of work (<c>Add</c> or a
/// change of loaded orders, and one flush) and twice by a stateless session. Each takes the orders
/// ready, so the measured work is the write; each sends one statement per row and commits once. The
/// unit of work sends the columns that changed, a stateless session every updatable one.
/// </summary>
public sealed class TorporOrderWrites(SessionFactory sessions, NpgsqlDataSource dataSource)
{
    /// <summary>The unit of work: tracks every order with <c>Add</c> and writes them with one flush.</summary>
    public async Task AddAndFlushAsync(IReadOnlyList<Order> orders)
    {
        await using var session = sessions.OpenSession();

        foreach (var order in orders)
        {
            session.Add(order);
        }

        await session.FlushAsync();
    }

    /// <summary>Stateless, one statement per order, in one transaction.</summary>
    public async Task InsertEachAsync(IReadOnlyList<Order> orders)
    {
        await using var session = sessions.OpenStatelessSession();
        await using var transaction = await session.BeginTransactionAsync();

        foreach (var order in orders)
        {
            await session.InsertAsync(order);
        }

        await transaction.CommitAsync();
    }

    /// <summary>Stateless, every order in one call, which is all or nothing on its own.</summary>
    public async Task InsertManyAsync(IReadOnlyList<Order> orders)
    {
        await using var session = sessions.OpenStatelessSession();

        await session.InsertMultipleAsync(orders);
    }

    /// <summary>
    /// The unit of work, prepared: loads each order by id and changes its notes, as the application
    /// did before the write. Returns what the measurement runs: one flush, then the disposal.
    /// </summary>
    public async Task<Func<Task>> LoadAndChangeAsync(IReadOnlyList<Order> orders)
    {
        var session = sessions.OpenSession();

        try
        {
            foreach (var order in orders)
            {
                var loaded = await session.GetAsync<Order, OrderId>(order.Id)
                    ?? throw new InvalidOperationException(
                        $"Order {order.Id.Value} is not stored."
                    );

                loaded.Annotate(OrderNotes.Next(loaded.Notes));
            }
        }
        catch
        {
            await session.DisposeAsync();

            throw;
        }

        return async () =>
        {
            await using (session)
            {
                await session.FlushAsync();
            }
        };
    }

    /// <summary>Stateless, one statement per order, in one transaction.</summary>
    public async Task UpdateEachAsync(IReadOnlyList<Order> orders)
    {
        await using var session = sessions.OpenStatelessSession();
        await using var transaction = await session.BeginTransactionAsync();

        foreach (var order in orders)
        {
            await session.UpdateAsync(order);
        }

        await transaction.CommitAsync();
    }

    /// <summary>Stateless, every order in one call, which is all or nothing on its own.</summary>
    public async Task UpdateManyAsync(IReadOnlyList<Order> orders)
    {
        await using var session = sessions.OpenStatelessSession();

        await session.UpdateMultipleAsync(orders);
    }

    /// <summary>Spike contender: every order in one <c>UPDATE ... FROM unnest(...)</c> statement.</summary>
    public Task UpdateUnnestAsync(IReadOnlyList<Order> orders) =>
        UnnestOrderUpdate.UpdateAsync(dataSource, orders);

    /// <summary>The unit of work whole cycle: loads by number, annotates every order, and flushes once.</summary>
    public async Task LoadChangeAndFlushAsync(OrderNumber number)
    {
        await using var session = sessions.OpenSession();

        var loaded = await session
            .Query<Order>()
            .Where(OrderColumns.Number.Eq(number))
            .OrderBy(OrderColumns.Id)
            .ListAsync();

        foreach (var order in loaded)
        {
            order.Annotate(OrderNotes.Next(order.Notes));
        }

        await session.FlushAsync();
    }

    /// <summary>Stateless whole cycle: loads by number, annotates, and updates one statement per order in one transaction.</summary>
    public async Task LoadChangeAndUpdateEachAsync(OrderNumber number)
    {
        await using var session = sessions.OpenStatelessSession();
        await using var transaction = await session.BeginTransactionAsync();

        var loaded = await session
            .Query<Order>()
            .Where(OrderColumns.Number.Eq(number))
            .OrderBy(OrderColumns.Id)
            .ListAsync();

        foreach (var order in loaded)
        {
            order.Annotate(OrderNotes.Next(order.Notes));

            await session.UpdateAsync(order);
        }

        await transaction.CommitAsync();
    }

    /// <summary>Stateless whole cycle: loads by number, annotates, and sends every update in one multiple call.</summary>
    public async Task LoadChangeAndUpdateManyAsync(OrderNumber number)
    {
        await using var session = sessions.OpenStatelessSession();

        var loaded = await session
            .Query<Order>()
            .Where(OrderColumns.Number.Eq(number))
            .OrderBy(OrderColumns.Id)
            .ListAsync();

        foreach (var order in loaded)
        {
            order.Annotate(OrderNotes.Next(order.Notes));
        }

        await session.UpdateMultipleAsync((IReadOnlyCollection<Order>)loaded);
    }

    /// <summary>Spike whole cycle: loads by number through a stateless session on one connection and transaction, annotates, and updates via <c>unnest</c>.</summary>
    public async Task LoadChangeAndUpdateUnnestAsync(OrderNumber number)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        List<Order> loaded;

        await using (
            var session = sessions
                .WithOptions()
                .Connection(connection)
                .Transaction(transaction)
                .OpenStatelessSession()
        )
        {
            loaded =
                (List<Order>)
                    await session
                        .Query<Order>()
                        .Where(OrderColumns.Number.Eq(number))
                        .OrderBy(OrderColumns.Id)
                        .ListAsync();
        }

        foreach (var order in loaded)
        {
            order.Annotate(OrderNotes.Next(order.Notes));
        }

        await UnnestOrderUpdate.ExecuteInTransactionAsync(connection, transaction, loaded);
        await transaction.CommitAsync();

        UnnestOrderUpdate.AdvanceVersions(loaded);
    }
}
