using System.Threading.Tasks;
using Torpor.Generators.Mapping.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>The names of enum check constraints (ADR-0021) are in users' databases: they must not move.</summary>
public sealed class EnumConstraintNameTests
{
    [Test]
    public async Task AShortNameIsTheTableTheColumnAndTheSuffix() =>
        await Assert
            .That(EnumConstraintName.For("appointments", "status"))
            .IsEqualTo("appointments_status_enum_check");

    [Test]
    public async Task ALongNameIsCutAndHashed() =>
        await Assert
            .That(EnumConstraintName.For(new string('a', 41), "é" + new string('b', 20)))
            .IsEqualTo(new string('a', 41) + "_" + "_fab2285d_enum_check");
}
