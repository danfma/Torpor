using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Ordering.App;

namespace Torpor.Samples.Tests.Sessions;

public sealed class HostedWalkthroughTests
{
    [Test]
    public async Task RegistersEveryCrossSessionExpectationAsItsOwnScopedStep()
    {
        var services = new ServiceCollection();

        services.AddOrderingWalkthrough();

        var scopedSteps = services
            .Where(descriptor => descriptor.Lifetime == ServiceLifetime.Scoped)
            .Select(descriptor => descriptor.ServiceType)
            .ToList();

        await Assert.That(scopedSteps).Contains(typeof(LoadCustomer));
        await Assert.That(scopedSteps).Contains(typeof(VerifyAnnotation));
        await Assert.That(scopedSteps).Contains(typeof(SummarizeOrder));
        await Assert.That(scopedSteps).Contains(typeof(VerifyDeletedOrder));
        await Assert.That(scopedSteps).Contains(typeof(VerifyRolledBackOrder));
        await Assert.That(scopedSteps).Contains(typeof(RePointOrder));
        await Assert.That(scopedSteps).Contains(typeof(VerifyRePointedOrder));
        await Assert.That(scopedSteps).Contains(typeof(RenameCustomer));
        await Assert.That(scopedSteps).Contains(typeof(VerifyRenamedCustomer));
        await Assert.That(scopedSteps).Contains(typeof(LoadTwoLines));
        await Assert.That(scopedSteps).Contains(typeof(RemoveLine));
        await Assert.That(scopedSteps).Contains(typeof(VerifyRemovedLine));
        await Assert.That(scopedSteps).Contains(typeof(LoadOneLine));
        await Assert.That(scopedSteps).Contains(typeof(DeleteOrderWithLines));
        await Assert.That(scopedSteps).Contains(typeof(VerifyDeletedOrderWithLines));
        await Assert.That(scopedSteps).Contains(typeof(CreateOrdersForABatch));
        await Assert.That(scopedSteps).Contains(typeof(LoadLinesInABatch));
        await Assert.That(scopedSteps).Contains(typeof(DeleteOrdersOfABatch));
        await Assert.That(scopedSteps).Contains(typeof(QueryThroughTheContext));
    }
}
