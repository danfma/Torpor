using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Domain.Orders.Reading;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Order = Ordering.Domain.Orders.Order;

namespace Torpor.Benchmarks.Contenders;

/// <summary>
/// The Torpor list contenders shared by <c>ReadOnlyListBenchmarks</c>,
/// <c>StatelessListBenchmarks</c>, and <see cref="StatelessListVerification"/> (ADR-0032 and
/// ADR-0033): tracked, read-only, stateless, and DTO projection over one slim array-enabled pool.
/// The entity contenders read all nine mapped columns through <c>ICriteria</c> (<c>WHERE id IN (...)</c>),
/// whereas <c>Dto</c> reads only the four summary columns (<c>number</c>, <c>status</c>,
/// <c>notes</c>, <c>total_amount</c>) through native SQL (<c>WHERE id = ANY($1)</c>).
/// </summary>
public sealed class TorporOrderListings : IDisposable
{
    /// <summary>One transformer for every session, as an application keeps one.</summary>
    private static readonly ResultTransformer<OrderSummary> Summaries =
        Transformers.AliasToBean<OrderSummary>();

    private readonly NpgsqlDataSource _source;
    private readonly SessionFactory _sessions;

    public TorporOrderListings(string connectionString)
    {
        _source = new NpgsqlSlimDataSourceBuilder(connectionString).EnableArrays().Build();
        _sessions = SessionFactory.Create(NpgsqlProvider.Create(_source), OrderingMappings.AddTo);
    }

    public async Task<int> CountTrackedAsync(OrderId[] ids)
    {
        await using var session = _sessions.OpenSession();

        return (await Listing(session, ids).ListAsync()).Count;
    }

    public async Task<int> CountReadOnlyAsync(OrderId[] ids)
    {
        await using var session = _sessions.OpenSession();

        return (await Listing(session, ids).SetReadOnly(true).ListAsync()).Count;
    }

    public async Task<int> CountStatelessAsync(OrderId[] ids)
    {
        await using var session = _sessions.OpenStatelessSession();

        return (
            await session
                .Query<Order>()
                .Where(OrderColumns.Id.In(ids))
                .OrderBy(OrderColumns.Id)
                .ListAsync()
        ).Count;
    }

    public async Task<int> CountDtoAsync(Guid[] keys)
    {
        await using var session = _sessions.OpenSession();

        return (
            await session
                .CreateSQLQuery(
                    $"SELECT number, status, notes, total_amount FROM orders WHERE id = ANY({keys}) ORDER BY id"
                )
                .SetResultTransformer(Summaries)
                .ListAsync()
        ).Count;
    }

    public async Task<IList<Order>> ListTrackedAsync(OrderId[] ids)
    {
        await using var session = _sessions.OpenSession();

        return await Listing(session, ids).ListAsync();
    }

    public async Task<IList<Order>> ListReadOnlyAsync(OrderId[] ids)
    {
        await using var session = _sessions.OpenSession();

        return await Listing(session, ids).SetReadOnly(true).ListAsync();
    }

    public async Task<IList<Order>> ListStatelessAsync(OrderId[] ids)
    {
        await using var session = _sessions.OpenStatelessSession();

        return await session
            .Query<Order>()
            .Where(OrderColumns.Id.In(ids))
            .OrderBy(OrderColumns.Id)
            .ListAsync();
    }

    public async Task<IList<OrderSummary>> ListDtoAsync(Guid[] keys)
    {
        await using var session = _sessions.OpenSession();

        return await session
            .CreateSQLQuery(
                $"SELECT number, status, notes, total_amount FROM orders WHERE id = ANY({keys}) ORDER BY id"
            )
            .SetResultTransformer(Summaries)
            .ListAsync();
    }

    public void Dispose() => _source.Dispose();

    private static ICriteria<Order> Listing(ISession session, OrderId[] ids) =>
        session.Query<Order>().Where(OrderColumns.Id.In(ids)).OrderBy(OrderColumns.Id);
}
