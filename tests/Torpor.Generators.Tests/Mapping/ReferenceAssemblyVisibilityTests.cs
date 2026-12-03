using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// Documents why the DSL declares private fields by name (ADR-0003): MSBuild compiles the
/// infrastructure against the domain's reference assembly, which has no private class members.
/// </summary>
public sealed class ReferenceAssemblyVisibilityTests
{
    [Test]
    public async Task PrivateClassMembersAreInvisible()
    {
        var order = GeneratorHarness.Compilation().GetTypeByMetadataName("Shop.Order")!;

        await Assert.That(order.GetMembers("_notes")).IsEmpty();
        await Assert.That(order.GetMembers("<Number>k__BackingField")).IsEmpty();

        await Assert
            .That(
                order.InstanceConstructors.Where(constructor => !constructor.IsImplicitlyDeclared)
            )
            .IsEmpty();
    }

    [Test]
    public async Task StructFieldsSurviveForLayout()
    {
        var money = GeneratorHarness.Compilation().GetTypeByMetadataName("Shop.Money")!;

        await Assert.That(money.GetMembers("<Amount>k__BackingField")).IsNotEmpty();
    }
}
