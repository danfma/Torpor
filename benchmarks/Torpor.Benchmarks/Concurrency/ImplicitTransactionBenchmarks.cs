using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Ordering.Benchmarks;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.Concurrency;

/// <summary>
/// What sending a flush of several writes in the implicit transaction costs against one atomic
/// batch (ADR-0010, Decision 3; benchmark note 0006), with Npgsql alone so nothing but the
/// transaction differs: N <c>UPDATE</c>s of the notes in one <see cref="NpgsqlBatch"/>, sent
/// without a transaction (<see cref="AtomicBatch"/>, which PostgreSQL runs as one implicit
/// transaction) or after <c>BeginTransaction</c> and followed by <c>Commit</c>
/// (<see cref="BatchInTransaction"/>), as Torpor now sends a flush that updates a versioned type.
/// Each operation opens a pooled connection, as a session does. The rows are apart from those every
/// other benchmark writes.
/// </summary>
[MemoryDiagnoser]
public class ImplicitTransactionBenchmarks
{
    private const int FirstRow = 801;
    private const string Update = "UPDATE orders SET notes = $1 WHERE id = $2";

    private NpgsqlDataSource _dataSource = null!;
    private IReadOnlyList<OrderId> _ids = [];
    private string _notes = OrderNotes.First;

    [Params(10, 100)]
    public int Count { get; set; }

    [GlobalSetup]
    public void Open()
    {
        _dataSource = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString).Build();
        _ids = SeedOrders.IdsFrom(FirstRow, Count);
    }

    [GlobalCleanup]
    public void Close() => _dataSource.Dispose();

    [Benchmark(Baseline = true)]
    public async Task AtomicBatch()
    {
        await using var connection = await _dataSource.OpenConnectionAsync();
        await using var batch = NewBatch(connection);

        await batch.ExecuteNonQueryAsync();
    }

    [Benchmark]
    public async Task BatchInTransaction()
    {
        await using var connection = await _dataSource.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var batch = NewBatch(connection);

        await batch.ExecuteNonQueryAsync();
        await transaction.CommitAsync();
    }

    private NpgsqlBatch NewBatch(NpgsqlConnection connection)
    {
        // A new value every operation, so every UPDATE changes its row.
        _notes = OrderNotes.Next(_notes);

        var batch = new NpgsqlBatch(connection);

        foreach (var id in _ids)
        {
            var command = new NpgsqlBatchCommand(Update);

            command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = _notes });
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id.Value });
            batch.BatchCommands.Add(command);
        }

        return batch;
    }
}
