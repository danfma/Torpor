using System.Threading.Tasks;
using Torpor.Sessions;

namespace Torpor.Samples.Tests.Contract;

public sealed class RegistryTests
{
    [Test]
    public async Task RegistersEveryMappingOfThisAssemblyOnce()
    {
        // TORP0023 keeps each entity to one mapping, so AddTo exists and the catalog accepts it.
        var catalog = new MappingCatalog();

        await Assert
            .That(() => global::Torpor.Samples.Tests.TorporMappings.AddTo(catalog))
            .ThrowsNothing();
    }
}
