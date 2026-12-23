using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>One row by identifier: a flat entity, then the hierarchy by its root and by its subtype.</summary>
public class HierarchyGetBenchmarks : HierarchyBenchmarks
{
    private int _operation;

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Stateful)]
    public async Task<FlatPayment?> Flat()
    {
        await using var session = Storage.Sessions.OpenSession();

        return await session.GetAsync<FlatPayment, Guid>(NextId());
    }

    [Benchmark]
    [BenchmarkCategory(Stateful)]
    public async Task<Payment?> Root()
    {
        await using var session = Storage.Sessions.OpenSession();

        return await session.GetAsync<Payment, Guid>(NextId());
    }

    [Benchmark]
    [BenchmarkCategory(Stateful)]
    public async Task<CardPayment?> Subtype()
    {
        await using var session = Storage.Sessions.OpenSession();

        return await session.GetAsync<CardPayment, Guid>(NextId());
    }

    [Benchmark(Baseline = true)]
    [BenchmarkCategory(Stateless)]
    public async Task<FlatPayment?> StatelessFlat()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        return await session.GetAsync<FlatPayment, Guid>(NextId());
    }

    [Benchmark]
    [BenchmarkCategory(Stateless)]
    public async Task<Payment?> StatelessRoot()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        return await session.GetAsync<Payment, Guid>(NextId());
    }

    [Benchmark]
    [BenchmarkCategory(Stateless)]
    public async Task<CardPayment?> StatelessSubtype()
    {
        await using var session = Storage.Sessions.OpenStatelessSession();

        return await session.GetAsync<CardPayment, Guid>(NextId());
    }

    private Guid NextId() => Storage.CardIds[++_operation % PaymentStorage.RowCount];
}
