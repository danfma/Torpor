using System.Threading.Tasks;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Tests.Mapping;

public sealed class BackingFieldsTests
{
    [Test]
    public async Task BackingFieldFollowsTheCompilerConvention()
    {
        await Assert
            .That(BackingFields.BackingField("Version"))
            .IsEqualTo("<Version>k__BackingField");
    }

    [Test]
    [Arguments("<Version>k__BackingField", "Version")]
    [Arguments("_version", null)]
    [Arguments("<>k__BackingField", null)]
    public async Task PropertyOfReadsTheBackingFieldName(string field, string? property)
    {
        await Assert.That(BackingFields.PropertyOf(field)).IsEqualTo(property);
    }
}
