using System.Collections.Generic;
using System.Threading.Tasks;
using NHibernate;
using Ordering.Domain.Orders;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>
/// The stateless write operations of the benchmarks with NHibernate's stateless session, a reference
/// only (ADR-0033). One transaction around every statement, as its documentation requires; the
/// batched form sets <see cref="BatchSize"/> on the session of a factory that defines it. Both write
/// every column of the order and check its version, as Torpor's do (see
/// <see cref="OrderHibernateMapping.BuildStatelessWriteFactory"/>).
/// </summary>
public sealed class NHibernateOrderWrites(ISessionFactory unbatched, ISessionFactory batched)
{
    /// <summary>The batch size of the batched contender, as <c>adonet.batch_size</c> and <c>SetBatchSize</c>.</summary>
    public const short BatchSize = 1_000;

    public Task InsertAsync(IReadOnlyList<Order> orders) => InsertAsync(unbatched, orders, false);

    public Task InsertBatchedAsync(IReadOnlyList<Order> orders) =>
        InsertAsync(batched, orders, true);

    public Task UpdateAsync(IReadOnlyList<Order> orders) => UpdateAsync(unbatched, orders, false);

    public Task UpdateBatchedAsync(IReadOnlyList<Order> orders) =>
        UpdateAsync(batched, orders, true);

    private static async Task InsertAsync(
        ISessionFactory factory,
        IReadOnlyList<Order> orders,
        bool batch
    )
    {
        using var session = factory.OpenStatelessSession();

        if (batch)
        {
            session.SetBatchSize(BatchSize);
        }

        using var transaction = session.BeginTransaction();

        foreach (var order in orders)
        {
            await session.InsertAsync(order);
        }

        await transaction.CommitAsync();
    }

    private static async Task UpdateAsync(
        ISessionFactory factory,
        IReadOnlyList<Order> orders,
        bool batch
    )
    {
        using var session = factory.OpenStatelessSession();

        if (batch)
        {
            session.SetBatchSize(BatchSize);
        }

        using var transaction = session.BeginTransaction();

        foreach (var order in orders)
        {
            await session.UpdateAsync(order);
        }

        await transaction.CommitAsync();
    }
}
