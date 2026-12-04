using System;
using System.Diagnostics.CodeAnalysis;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Torpor.Npgsql.Binding;
using Torpor.Sql.Binding;

namespace Torpor.Benchmarks.Binding;

/// <summary>
/// ADR-0004 prototype 8 (d): <c>Add&lt;T&gt;</c> and <c>AddNull&lt;T&gt;</c> with a value type,
/// through the <see cref="IParameterBinder"/> interface (a generic virtual call, as the session
/// makes it) and directly on the sealed <see cref="NpgsqlParameterBinder"/>, next to the
/// hand-written Npgsql equivalent. Each operation creates one Npgsql parameter and clears the
/// collection, so the parameter's allocation is in every row.
/// </summary>
[MemoryDiagnoser]
public class ParameterBinderBenchmarks : IDisposable
{
    private readonly NpgsqlCommand _command = new();

    // An instance field typed as the interface, as the session holds it: the JIT cannot prove its
    // type, so the call stays an interface call unless dynamic PGO guesses it (see the report).
    [SuppressMessage(
        "Performance",
        "CA1859:Use concrete types when possible for improved performance",
        Justification = "The interface call is what this benchmark measures."
    )]
    private readonly IParameterBinder _binder = NpgsqlParameterBinder.Instance;

    [Benchmark(Baseline = true)]
    public void AddDirect()
    {
        NpgsqlParameterBinder.Instance.Add(_command.Parameters, 42);
        _command.Parameters.Clear();
    }

    [Benchmark]
    public void AddThroughInterface()
    {
        _binder.Add(_command.Parameters, 42);
        _command.Parameters.Clear();
    }

    [Benchmark]
    public void AddHandWritten()
    {
        _command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = 42 });
        _command.Parameters.Clear();
    }

    [Benchmark]
    public void AddNullDirect()
    {
        NpgsqlParameterBinder.Instance.AddNull<int>(_command.Parameters);
        _command.Parameters.Clear();
    }

    [Benchmark]
    public void AddNullThroughInterface()
    {
        _binder.AddNull<int>(_command.Parameters);
        _command.Parameters.Clear();
    }

    public void Dispose()
    {
        _command.Dispose();
        GC.SuppressFinalize(this);
    }
}
