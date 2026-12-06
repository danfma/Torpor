using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Benchmarks.Database;
using Torpor.Benchmarks.Hydration;
using Torpor.Conversion;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Conversion;

/// <summary>
/// The per-read cost of <see cref="ValueConversions.Read{T}"/> (ADR-0006, Decision 5) against the
/// typed getter a hand-written reader calls, with no I/O per operation. Each category compares one
/// type with its own hand-written baseline, on two readers: the in-memory row of the hydration
/// benchmarks, whose tiny getters the JIT can inline, and the real <see cref="NpgsqlDataReader"/>
/// kept positioned on a seeded row, as <see cref="NpgsqlRowBenchmarks"/> does. A development
/// guide, not a public claim.
/// </summary>
[MemoryDiagnoser]
[CategoriesColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
public class ValueConversionReadBenchmarks : IDisposable
{
    private const string Query = "SELECT id, version, number FROM orders WHERE id = $1";

    private ValueConversions _conversions = null!;
    private NpgsqlDataSource? _dataSource;
    private NpgsqlConnection? _connection;
    private NpgsqlCommand? _command;
    private int _idColumn;
    private int _versionColumn;
    private int _numberColumn;

    // Typed as the abstract base, as provider-neutral code and the registry see a reader.
    [SuppressMessage(
        "Performance",
        "CA1859:Use concrete types when possible for improved performance",
        Justification = "The virtual typed getters are what both sides of each row call."
    )]
    private DbDataReader _row = null!;

    /// <summary>The reader every row of a run reads from.</summary>
    [Params(ReaderKind.InMemory, ReaderKind.Npgsql)]
    public ReaderKind Reader { get; set; }

    /// <summary>Builds the registry the Ordering mappings register and positions the row.</summary>
    [GlobalSetup]
    public void Prepare()
    {
        var catalog = new MappingCatalog();

        OrderingMappings.AddTo(catalog);

        _conversions = catalog.BuildConversions();
        _row = Reader == ReaderKind.Npgsql ? OpenNpgsqlRow() : OpenInMemoryRow();

        // Every registry row against its own hand-written row, so a wrong column fails the run.
        var differs =
            RegistryInt32() != TypedGetterInt32()
            || RegistryOrderId() != TypedGetterOrderId()
            || RegistryNullableInt32() != TypedGetterNullableInt32()
            || RegistryString() != TypedGetterString();

        if (differs)
        {
            throw new InvalidOperationException(
                "The registry read another value than the getters."
            );
        }
    }

    /// <summary><c>GetInt32</c>, by hand.</summary>
    [Benchmark(Baseline = true)]
    [BenchmarkCategory("int")]
    public int TypedGetterInt32() => _row.GetInt32(_versionColumn);

    /// <summary>A provider type: the slot misses, then the same typed getter.</summary>
    [Benchmark]
    [BenchmarkCategory("int")]
    public int RegistryInt32() => _conversions.Read<int>(_row, _versionColumn);

    /// <summary><c>GetGuid</c> and the converter, by hand.</summary>
    [Benchmark(Baseline = true)]
    [BenchmarkCategory("OrderId")]
    public OrderId TypedGetterOrderId() => OrderIdConverter.FromProvider(_row.GetGuid(_idColumn));

    /// <summary>A value object: the slot hits, then one virtual call into its entry.</summary>
    [Benchmark]
    [BenchmarkCategory("OrderId")]
    public OrderId RegistryOrderId() => _conversions.Read<OrderId>(_row, _idColumn);

    /// <summary><c>IsDBNull</c>, then <c>GetInt32</c>, by hand.</summary>
    [Benchmark(Baseline = true)]
    [BenchmarkCategory("int?")]
    public int? TypedGetterNullableInt32() =>
        _row.IsDBNull(_versionColumn) ? null : _row.GetInt32(_versionColumn);

    /// <summary>The core's nullable set: the slot hits, then one virtual call into its entry.</summary>
    [Benchmark]
    [BenchmarkCategory("int?")]
    public int? RegistryNullableInt32() => _conversions.Read<int?>(_row, _versionColumn);

    /// <summary><c>GetString</c>, by hand.</summary>
    [Benchmark(Baseline = true)]
    [BenchmarkCategory("string")]
    public string TypedGetterString() => _row.GetString(_numberColumn);

    /// <summary>
    /// A reference type: <c>Read&lt;string&gt;</c> runs as shared generic code, so finding
    /// <c>ValueSlot&lt;string&gt;.Index</c> goes through the method's generic dictionary; then the
    /// slot misses and the same typed getter reads the column.
    /// </summary>
    [Benchmark]
    [BenchmarkCategory("string")]
    public string RegistryString() => _conversions.Read<string>(_row, _numberColumn);

    /// <summary>
    /// Releases the reader and the Npgsql objects. BenchmarkDotNet 0.15.8 never calls
    /// <see cref="IDisposable.Dispose"/> on a benchmark instance (its host template wires only
    /// <c>[GlobalCleanup]</c>), hence the attribute. Each object is released only if setup got
    /// that far.
    /// </summary>
    [GlobalCleanup]
    public void Dispose()
    {
        if (_row is not null)
        {
            _row.Dispose();
        }

        _command?.Dispose();
        _connection?.Dispose();
        _dataSource?.Dispose();
        GC.SuppressFinalize(this);
    }

    private InMemoryOrderReader OpenInMemoryRow()
    {
        var reader = new InMemoryOrderReader();

        reader.Read();
        _idColumn = 0;
        _versionColumn = 5;
        _numberColumn = 1;

        return reader;
    }

    private NpgsqlDataReader OpenNpgsqlRow()
    {
        _dataSource = NpgsqlDataSource.Create(BenchmarkDatabase.ConnectionString);
        _connection = _dataSource.OpenConnection();
        _command = new NpgsqlCommand(Query, _connection);

        _command.Parameters.Add(
            new NpgsqlParameter<Guid> { TypedValue = SeedOrders.IdAt(SeedOrders.ReadRow).Value }
        );

        var reader = _command.ExecuteReader();

        if (!reader.Read())
        {
            reader.Dispose();

            throw new InvalidOperationException("The seeded order to read is missing.");
        }

        _idColumn = 0;
        _versionColumn = 1;
        _numberColumn = 2;

        return reader;
    }

    /// <summary>Which reader a run reads from.</summary>
    public enum ReaderKind
    {
        /// <summary>The in-memory row of the hydration benchmarks.</summary>
        InMemory,

        /// <summary>The real Npgsql reader on a seeded row.</summary>
        Npgsql,
    }
}
