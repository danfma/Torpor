using System;
using System.Threading.Tasks;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Pins what linking the children of a key-owning collection allocates (ADR-0019): a new parent with
/// N children links N entries in order, and an array that grew by one entry each time would allocate
/// O(N squared) bytes.
/// </summary>
[NotInParallel]
public sealed class OwnerLinksAllocationTests
{
    private const int Children = 10_000;

    private static readonly long ReferenceBytes = IntPtr.Size;

    /// <summary>The array of references the links end with.</summary>
    private static readonly long FinalArrayBytes = Children * ReferenceBytes;

    /// <summary>Four times the final array: doubling allocates about twice that with its copies, one array per child would allocate far more.</summary>
    private static readonly long MostBytes = 4 * FinalArrayBytes;

    [Test]
    public async Task LinkingTenThousandChildrenAllocatesAtMostFourTimesTheFinalArray()
    {
        var links = default(OwnerLinks);
        var owner = new object();
        var key = new OwnerKey();

        // The first link allocates the key's closure, if any, and the first array.
        links.TryLink(0, owner, key, out _);

        var before = GC.GetAllocatedBytesForCurrentThread();

        for (var index = 1; index < Children; index++)
        {
            links.TryLink(index, owner, key, out _);
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        await Assert.That(allocated).IsLessThanOrEqualTo(MostBytes);
        await Assert.That(links.Capacity).IsGreaterThanOrEqualTo(Children);
    }

    private sealed class OwnerKey : ICollectionOwnerKey
    {
        public void Bind(object owner, ParameterSink sink) { }

        public void BindForInsert(object owner, ParameterSink sink) { }

        public object Identify(object owner) => 0;
    }
}
