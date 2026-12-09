using System;
using System.Linq;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.Collections;

namespace Torpor.Benchmarks.Collections;

/// <summary>
/// Clean flush of N loaded owners whose global-child bags were read and never modified.
/// Members are inserted and read inside a supplied transaction, then rolled back at cleanup.
/// Varying both owners and members exposes an accidental per-member walk on the clean write path.
/// </summary>
[MemoryDiagnoser]
public class InitializedBagFlushBenchmarks
{
    private NpgsqlDataSource _dataSource = null!;
    private NpgsqlConnection _connection = null!;
    private NpgsqlTransaction _transaction = null!;
    private ISession _session = null!;

    [Params(1, 100, 1000)]
    public int Count { get; set; }

    [Params(10, 100)]
    public int MembersPerOwner { get; set; }

    [GlobalSetup]
    public void ReadBags()
    {
        _dataSource = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString)
            .EnableArrays()
            .Build();

        _connection = _dataSource.OpenConnection();
        _transaction = _connection.BeginTransaction();

        var ids = SeedOrders.IdsFrom(SeedOrders.FirstChildlessRow, Count);

        using (
            var command = new NpgsqlCommand(
                """
                INSERT INTO order_lines (id, description, quantity, order_id)
                SELECT md5('initialized-bag-' || owner_id::text || '-' || position::text)::uuid,
                       'initialized bag flush benchmark', position, owner_id
                FROM unnest($1::uuid[]) AS owner_id
                CROSS JOIN generate_series(1, $2::integer) AS position
                """,
                _connection,
                _transaction
            )
        )
        {
            command.Parameters.Add(
                new NpgsqlParameter<Guid[]> { TypedValue = ids.Select(id => id.Value).ToArray() }
            );

            command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = MembersPerOwner });
            command.ExecuteNonQuery();
        }

        _session = SessionFactory
            .Create(NpgsqlProvider.Create(_dataSource), OrderingMappings.AddTo)
            .WithOptions()
            .Connection(_connection)
            .Transaction(_transaction)
            .OpenSession();

        foreach (var id in ids)
        {
            var owner = _session.Get<Order, OrderId>(id)
                ?? throw new InvalidOperationException("The seeded childless order is missing.");

            var count = owner.Lines.Count();
            var bag = (PersistentBag<OrderLine>)owner.Lines;

            if (count != MembersPerOwner || !bag.IsInitialized || bag.Modified)
            {
                throw new InvalidOperationException(
                    "The benchmark requires a read, unmodified bag."
                );
            }
        }
    }

    [GlobalCleanup]
    public void Close()
    {
        _session.Dispose();
        _transaction.Rollback();
        _transaction.Dispose();
        _connection.Dispose();
        _dataSource.Dispose();
    }

    [Benchmark]
    public void Flush() => _session.Flush();
}
