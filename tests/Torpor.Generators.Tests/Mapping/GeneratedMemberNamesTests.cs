using System.Threading.Tasks;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Tests.Mapping;

public sealed class GeneratedMemberNamesTests
{
    [Test]
    [Arguments("_placedAt", "PlacedAt")]
    [Arguments("__notes", "Notes")]
    [Arguments("<Version>k__BackingField", "Version")]
    [Arguments("_", "_")]
    [Arguments("__", "__")]
    public async Task MemberNameComesFromTheFieldName(string field, string member)
    {
        await Assert.That(GeneratedMemberNames.Of(field)).IsEqualTo(member);
    }

    [Test]
    [Arguments("_")]
    [Arguments("__")]
    [Arguments("Accessors")]
    [Arguments("Instantiate")]
    [Arguments("OrderSnapshot")]
    [Arguments("ToString")]
    [Arguments("class")]
    public async Task RejectsNamesTheGeneratedCodeCannotUse(string name)
    {
        await Assert.That(new GeneratedMemberNames("Order").Accepts(name)).IsFalse();
    }
}
