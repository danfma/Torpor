using System;
using System.Threading.Tasks;
using BenchmarkDotNet.Attributes;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>One row by identifier: a flat entity, then the hierarchy by its root and by its subtype.</summary>
/// <remarks>
/// All three read the same card row from a table of the same size. The root and the subtype send the
/// same statement, filtered by the identifier alone: the subtype adds only its adapter and the check
/// of the row's type, in the client.
/// <para>
/// Read the allocations from a warm run. A Dry run measures the first call, and an asynchronous call
/// allocates a few hundred bytes more or less with how often it waits for the socket.
/// </para>
/// </remarks>
public class HierarchyGetBenchmarks : HierarchyBenchmarks
{
    private const string Stateful = nameof(Stateful);
    private const string Stateless = nameof(Stateless);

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
    protected override async Task PrepareArgumentsAsync()
    {
        await using var session = Storage.Sessions.OpenSession();

        var id = Storage.CardIds[0];

        Ensure(await session.GetAsync<FlatPayment, Guid>(id) is not null, "the flat row");

        Ensure(await session.GetAsync<CardPayment, Guid>(id) is not null, "the card row");

        // A new session, or the root would be answered by the card already tracked.
        await using var rootSession = Storage.Sessions.OpenSession();

        Ensure(
            await rootSession.GetAsync<Payment, Guid>(id) is CardPayment,
            "the card row by the root"
        );

        await using var stateless = Storage.Sessions.OpenStatelessSession();

        Ensure(
            await stateless.GetAsync<FlatPayment, Guid>(id) is not null,
            "the flat row, stateless"
        );

        Ensure(await stateless.GetAsync<Payment, Guid>(id) is CardPayment, "the root, stateless");

        Ensure(await stateless.GetAsync<CardPayment, Guid>(id) is not null, "the card, stateless");
    }

    private Guid NextId() => Storage.CardIds[++_operation % PaymentStorage.RowsPerKind];
}
