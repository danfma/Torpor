using System;
using System.Data.Common;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>
/// Taking the column map of a result from a full cache (ADR-0042, slice 2), against a reader with
/// the real header: a text that is cached, and one that is not and so is resolved every time.
/// </summary>
[MemoryDiagnoser]
public class ColumnMapCacheBenchmarks
{
    private const int Rows = 1;

    private NpgsqlDataSource _source = null!;
    private ResultHeader _header = null!;
    private Action<string, DbDataReader> _holdingTheText = null!;
    private Action<string, DbDataReader> _fullOfOthers = null!;
    private string _text = null!;

    [Params("narrow", "wide", "projection")]
    public string Shape { get; set; } = "";

    [GlobalSetup]
    public async Task SetupAsync()
    {
        var connectionString = BenchmarkDatabase.ConnectionString;
        var shape = MeasuredShape.Named(Shape);

        await MeasuredDatabase.CreateAsync(connectionString);

        _source = NpgsqlDataSource.Create(connectionString);
        _header = await ResultHeader.OpenAsync(_source, shape);
        _text = (await CommandTexts.OfAsync(_source, shape, Rows))[CacheFill.MeasuredFilters];

        var holding = Factory();
        var others = Factory();

        await CacheFill.WithMeasuredTextAsync(holding, shape, Rows);
        await CacheFill.WithoutMeasuredTextAsync(others, shape, Rows);

        _holdingTheText = shape.ColumnMapsIn(holding);
        _fullOfOthers = shape.ColumnMapsIn(others);
    }

    [GlobalCleanup]
    public async Task CleanupAsync()
    {
        await _header.DisposeAsync();
        await _source.DisposeAsync();
    }

    [Benchmark(Baseline = true)]
    public void Hit() => _holdingTheText(_text, _header.Reader);

    [Benchmark]
    public void MissOnAFullCache() => _fullOfOthers(_text, _header.Reader);

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(_source), TorporMappings.AddTo);
}
