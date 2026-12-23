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

    /// <summary>Checks that the identifiers find a row, since a miss would be measured as fast.</summary>
    protected override void PrepareArguments()
    {
        using var session = Storage.Sessions.OpenSession();

        var id = Storage.CardIds[0];

        PaymentStorage.Ensure(session.Get<FlatPayment, Guid>(id) is not null, "the flat row");
        PaymentStorage.Ensure(session.Get<CardPayment, Guid>(id) is not null, "the card row");
    }

    private Guid NextId() => Storage.CardIds[++_operation % PaymentStorage.RowCount];
}
