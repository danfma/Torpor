using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Kernel;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Pins what ADR-0022 says a reference costs: 32 bytes with a 16-byte key, and nothing to match,
/// deconstruct or read through the convenience members, so hydrating a row's reference allocates
/// nothing for the reference itself (the benchmarks of notes 0014 and 0015 removed per-row boxes).
/// </summary>
[NotInParallel]
public sealed class ReferenceAllocationTests
{
    private const int Iterations = 100_000;

    [Test]
    public async Task AReferenceWithAGuidKeyIs32Bytes()
    {
        await Assert.That(Unsafe.SizeOf<Reference<Customer, CustomerId>>()).IsEqualTo(32);
    }

    [Test]
    public async Task MatchingAKeyOnlyAndALoadedReferenceAllocatesNothing()
    {
        var customer = new Customer(CustomerId.From(Guid.NewGuid()), "Ana");
        Reference<Customer, CustomerId> keyOnly = customer.Id;
        Reference<Customer, CustomerId> loaded = customer;

        var bytes = Measure(() =>
        {
            var seen = 0;

            for (var i = 0; i < Iterations; i++)
            {
                seen += Match(keyOnly);
                seen += Match(loaded);
            }

            return seen;
        });

        await Assert.That(bytes).IsEqualTo(0);
    }

    [Test]
    public async Task ReadingTheConvenienceMembersAndTheStatesAllocatesNothing()
    {
        var customer = new Customer(CustomerId.From(Guid.NewGuid()), "Ana");
        Reference<Customer, CustomerId> keyOnly = customer.Id;
        Reference<Customer, CustomerId> loaded = customer;

        var bytes = Measure(() =>
        {
            var seen = 0;

            for (var i = 0; i < Iterations; i++)
            {
                seen += keyOnly.HasValue ? 1 : 0;
                seen += loaded.IsLoaded ? 1 : 0;
                seen += keyOnly.Key == customer.Id ? 1 : 0;
                seen += loaded.Key == customer.Id ? 1 : 0;
                seen += loaded.Target.Name.Length;
                seen += keyOnly.TryGetValue(out Unloaded<CustomerId> _) ? 1 : 0;
                seen += loaded.TryGetValue(out Loaded<Customer> _) ? 1 : 0;
            }

            return seen;
        });

        await Assert.That(bytes).IsEqualTo(0);
    }

    private static int Match(Reference<Customer, CustomerId> reference) =>
        reference switch
        {
            Loaded<Customer>(var customer) => customer.Name.Length,
            Unloaded<CustomerId>(var key) => key.Value == Guid.Empty ? 0 : 1,
            null => -1,
        };

    private static long Measure(Func<int> work)
    {
        // Warm up so the JIT's own allocations are not counted.
        _ = work();

        var before = GC.GetAllocatedBytesForCurrentThread();

        _ = work();

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
