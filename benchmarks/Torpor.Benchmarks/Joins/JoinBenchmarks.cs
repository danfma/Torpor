using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// What the join write benchmarks share (issue #202). One invocation runs
/// <see cref="LinkSets.Operations"/> operations, each on owners of its own, and BenchmarkDotNet
/// divides by that number, so a result is one operation. The join table is restored before each
/// iteration, outside the measured time.
/// </summary>
public abstract class JoinBenchmarks : IDisposable
{
    private protected JoinLayout Layout { get; private set; } = null!;

    private protected Link[][] Sets { get; private set; } = [];

    private protected JoinStorage Storage { get; private set; } = null!;

    private protected NpgsqlDataSource DataSource => Storage.DataSource;

    private protected void Open(JoinKeyShape shape, int rows)
    {
        Layout = JoinLayout.Of(shape);
        Sets = LinkSets.Of(shape, rows);
        Storage = new JoinStorage(BenchmarkDatabase.ConnectionString, Layout);
        Storage.Create();
    }

    private protected void Restore(Link[][] stored) => Storage.Restore(stored);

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
            // Open may have failed before it made the storage; its error is the one to show.
            Storage?.Dispose();
        }
    }

    /// <summary>The benchmark classes of <paramref name="assembly"/> that derive from this one.</summary>
    /// <param name="assembly">The benchmark assembly.</param>
    /// <returns>The classes, which the host's check of the join writes runs for.</returns>
    public static IEnumerable<Type> ClassesOf(Assembly assembly) =>
        assembly
            .GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(JoinBenchmarks)));
}
