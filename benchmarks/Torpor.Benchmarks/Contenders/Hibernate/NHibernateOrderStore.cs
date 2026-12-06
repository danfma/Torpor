using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NHibernate;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>
/// The benchmark operations with NHibernate, a reference only. Reads use a stateless session
/// (NHibernate's read without a first-level cache or snapshots); a change uses a session inside a
/// transaction, as NHibernate's documentation requires.
/// </summary>
public sealed class NHibernateOrderStore(ISessionFactory sessions)
{
    public async Task<Order?> FindAsync(OrderId id)
    {
        using var session = sessions.OpenStatelessSession();

        return await session.GetAsync<Order>(id);
    }

    public async Task<int> FindManyAsync(IReadOnlyList<OrderId> ids)
    {
        using var session = sessions.OpenStatelessSession();

        var found = 0;

        foreach (var id in ids)
        {
            if (await session.GetAsync<Order>(id) is not null)
            {
                found++;
            }
        }

        return found;
    }

    public async Task AnnotateAsync(OrderId id)
    {
        using var session = sessions.OpenSession();
        using var transaction = session.BeginTransaction();

        var order = await session.GetAsync<Order>(id)
            ?? throw new InvalidOperationException($"Order {id.Value} is not seeded.");

        order.Annotate(OrderNotes.Next(order.Notes));

        await transaction.CommitAsync();
    }

    public async Task LoadUnchangedAsync(OrderId id)
    {
        using var session = sessions.OpenSession();
        using var transaction = session.BeginTransaction();

        await session.GetAsync<Order>(id);
        await transaction.CommitAsync();
    }

    // The column is PostgreSQL integer, which NHibernate reads as Int32 by default; no AddScalar.
    public async Task<int> VersionAsync(OrderId id)
    {
        using var session = sessions.OpenStatelessSession();

        return await session
            .CreateSQLQuery("SELECT version FROM orders WHERE id = :id")
            .SetGuid("id", id.Value)
            .UniqueResultAsync<int>();
    }

    public async Task<int> StampNotesAsync(OrderId id)
    {
        using var session = sessions.OpenStatelessSession();

        return await session
            .CreateSQLQuery("UPDATE orders SET notes = :notes WHERE id = :id")
            .SetString("notes", OrderNotes.Stamped)
            .SetGuid("id", id.Value)
            .ExecuteUpdateAsync();
    }
}
