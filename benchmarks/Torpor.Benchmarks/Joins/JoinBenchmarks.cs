using System;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// What the join write benchmarks share (issue #202). One invocation runs
/// <see cref="LinkSets.Operations"/> operations, each on owners of its own, so a result is that many
/// operations. The join table is restored before each iteration, outside the measured time.
/// </summary>
public abstract class JoinBenchmarks : IDisposable
{
    private JoinStorage _storage = null!;

    private protected JoinLayout Layout { get; private set; } = null!;

    private protected Link[][] Sets { get; private set; } = [];

    private protected NpgsqlDataSource DataSource => _storage.DataSource;

    private protected void Open(JoinKeyShape shape, int rows)
    {
        Layout = JoinLayout.Of(shape);
        Sets = LinkSets.Of(shape, rows);
        _storage = new JoinStorage(BenchmarkDatabase.ConnectionString, Layout);
        _storage.Create();
    }

    private protected void Restore(Link[][] stored) => _storage.Restore(stored);

    private protected JoinStorage Storage => _storage;

    [GlobalCleanup]
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (disposing)
        {
            _storage.Dispose();
        }
    }
}
