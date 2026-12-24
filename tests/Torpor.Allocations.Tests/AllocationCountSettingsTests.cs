using System.Runtime;
using System.Threading.Tasks;

namespace Torpor.Allocations.Tests;

/// <summary>The runtime setting the pins of this project need (tests/Directory.Build.props).</summary>
public sealed class AllocationCountSettingsTests
{
    [Test]
    public async Task ThePinsRunWithoutAConcurrentGarbageCollector()
    {
        // Batch is the latency mode of a runtime whose concurrent GC is off.
        await Assert.That(GCSettings.LatencyMode).IsEqualTo(GCLatencyMode.Batch);
    }
}
