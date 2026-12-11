using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.EndToEnd;

/// <summary>
/// One native entity query three ways (ADR-0023, slice 2, Decision 7): the statement written with
/// literal names (the control), the same statement written by hand with the mapped-name holes of the
/// generated columns, and the <c>[Sql]</c> method of the sample's repository, which the generator
/// writes with the same holes. Each reads one order into a fresh session, so the three differ only
/// in how the text is assembled: literals are copied, a mapped name is copied from the names the
/// factory rendered once. Allocated bytes and time are the numbers the ADR asks for.
/// </summary>
[MemoryDiagnoser]
public class SqlEntityQueryBenchmarks
{
    private static readonly OrderId Id = SeedOrders.IdAt(SeedOrders.ReadRow);

    private NpgsqlDataSource _source = null!;
    private SessionFactory _sessions = null!;

    [GlobalSetup]
    public void Open()
    {
        _source = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString)
            .EnableArrays()
            .Build();

        _sessions = SessionFactory.Create(NpgsqlProvider.Create(_source), OrderingMappings.AddTo);
    }

    [GlobalCleanup]
    public void Close()
    {
        _source?.Dispose();
    }

    [Benchmark(Baseline = true)]
    public async Task<Order?> Literal()
    {
        await using var session = _sessions.OpenSession();

        return await session
            .CreateSQLQuery(
                $"SELECT \"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\" FROM \"orders\" o WHERE o.\"id\" = {Id}"
            )
            .AddEntity<Order>()
            .UniqueResultAsync();
    }

    [Benchmark]
    public async Task<Order?> Mapped()
    {
        await using var session = _sessions.OpenSession();

        return await session
            .CreateSQLQuery(
                $"SELECT {OrderColumns.All("o")} FROM {OrderColumns.Table} o WHERE {OrderColumns.Id.Of("o")} = {Id}"
            )
            .AddEntity<Order>()
            .UniqueResultAsync();
    }

    [Benchmark]
    public async Task<Order?> Generated()
    {
        await using var session = _sessions.OpenSession();

        return await new OrderingSession(session).Orders.FindNative(Id);
    }
}
