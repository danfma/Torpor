using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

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

    /// <summary>
    /// Pins what the component nullability check (TORP0015) relies on: the nullable annotation of a
    /// private struct field survives in the reference assembly, and a field compiled without
    /// annotations reads as oblivious.
    /// </summary>
    [Test]
    public async Task StructFieldNullabilitySurvives()
    {
        var compilation = GeneratorHarness.Compilation();

        await Assert
            .That(FieldAnnotation(compilation, "Shop.Remark", "_note"))
            .IsEqualTo(NullableAnnotation.Annotated);

        await Assert
            .That(FieldAnnotation(compilation, "Shop.LegacyRemark", "_note"))
            .IsEqualTo(NullableAnnotation.None);
    }

    private static NullableAnnotation FieldAnnotation(
        Compilation compilation,
        string type,
        string field
    ) =>
        compilation
            .GetTypeByMetadataName(type)!
            .GetMembers(field)
            .OfType<IFieldSymbol>()
            .Single()
            .Type.NullableAnnotation;
}
