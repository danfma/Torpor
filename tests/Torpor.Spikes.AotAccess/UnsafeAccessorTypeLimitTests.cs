using System;
using System.Threading.Tasks;
using Torpor.Spikes.AotAccess.Hydration;

namespace Torpor.Spikes.AotAccess;

/// <summary>
/// Why the specification's §2.3 design (an internal lazy struct reached from the infrastructure)
/// cannot work: <c>UnsafeAccessorType</c> cannot describe a field whose type is inaccessible.
/// </summary>
public sealed class UnsafeAccessorTypeLimitTests
{
    [Test]
    public async Task ResolvesInternalTypeWhereSupported()
    {
        // Control: same attribute and type-name string, on a constructor. If this fails, the
        // negative tests below would be failing for the wrong reason.
        var audit = OrderHydration.CreateInternalAudit();

        await Assert.That(audit.GetType().Name).IsEqualTo("InternalAudit");
    }

    [Test]
    public async Task CannotReachFieldOfInternalStructType()
    {
        var order = OrderHydration.Create();

        await Assert
            .That(() => OrderHydration.InternalCustomer(order))
            .Throws<NotSupportedException>();
    }

    [Test]
    public async Task CannotReachFieldOfInternalClassType()
    {
        var order = OrderHydration.Create();

        await Assert
            .That(() => OrderHydration.InternalAudit(order))
            .Throws<NotSupportedException>();
    }
}
