using System.Collections.Generic;
using System.Threading.Tasks;
using NHibernate;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;
using HibernateOrder = NHibernate.Criterion.Order;
using HibernateRestrictions = NHibernate.Criterion.Restrictions;
using Order = Ordering.Domain.Orders.Order;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>
/// The stateless write operations of the benchmarks with NHibernate's stateless session, a reference
/// only (ADR-0033). One transaction around every statement, as its documentation requires. One
/// instance is one contender: the factory it writes through, and the batch size it sets on the
/// session (<see langword="null"/> for none). The factory sends every column of the order and checks
/// its version, as Torpor's stateless writes do (see
/// <see cref="OrderHibernateMapping.BuildStatelessWriteFactory"/>).
/// </summary>
public sealed class NHibernateOrderWrites(ISessionFactory factory, short? batchSize)
{
    /// <summary>Gets the statements the factory has prepared, when it was built to count them; else zero.</summary>
    public long PreparedStatements => factory.Statistics.PrepareStatementCount;

    /// <summary>Gets the queries the factory has executed, when it was built to count them; else zero.</summary>
    public long ExecutedQueries => factory.Statistics.QueryExecutionCount;

    /// <summary>The batch size of the batched contender, as <c>adonet.batch_size</c> and <c>SetBatchSize</c>.</summary>
    public const short BatchSize = 1_000;

    public async Task InsertAsync(IReadOnlyList<Order> orders)
    {
        using var session = OpenSession();
        using var transaction = session.BeginTransaction();

        foreach (var order in orders)
        {
            await session.InsertAsync(order);
        }

        await transaction.CommitAsync();
    }

    public async Task UpdateAsync(IReadOnlyList<Order> orders)
    {
        using var session = OpenSession();
        using var transaction = session.BeginTransaction();

        foreach (var order in orders)
        {
            await session.UpdateAsync(order);
        }

        await transaction.CommitAsync();
    }

    /// <summary>Whole cycle: loads by number, annotates every order, and updates within one transaction.</summary>
    public async Task LoadChangeAndUpdateAsync(OrderNumber number)
    {
        using var session = OpenSession();
        using var transaction = session.BeginTransaction();

        var loaded = await session
            .CreateCriteria<Order>()
            .Add(HibernateRestrictions.Eq("Number", number))
            .AddOrder(HibernateOrder.Asc("_id"))
            .ListAsync<Order>();

        foreach (var order in loaded)
        {
            order.Annotate(OrderNotes.Next(order.Notes));

            await session.UpdateAsync(order);
        }

        await transaction.CommitAsync();
    }

    private IStatelessSession OpenSession()
    {
        var session = factory.OpenStatelessSession();

        if (batchSize is { } size)
        {
            session.SetBatchSize(size);
        }

        return session;
    }
}
