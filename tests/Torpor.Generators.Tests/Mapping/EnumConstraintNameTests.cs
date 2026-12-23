using System.Text;
using System.Threading.Tasks;
using Torpor.Generators.Mapping.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>The check constraint name of an enum column: deterministic and at most 63 bytes (ADR-0021, Decision 9).</summary>
public sealed class EnumConstraintNameTests
{
    [Test]
    public async Task AShortNameIsTheTableTheColumnAndCheck()
    {
        await Assert
            .That(EnumConstraintName.For("orders", "status"))
            .IsEqualTo("orders_status_enum_check");
    }

    [Test]
    public async Task ALongNameIsShortenedWithAHashAndStaysWithinTheLimit()
    {
        var name = EnumConstraintName.For(new string('t', 40), new string('c', 40));

        await Assert.That(Encoding.UTF8.GetByteCount(name)).IsLessThanOrEqualTo(63);
        await Assert.That(name).EndsWith("_enum_check");
        await Assert.That(name).StartsWith("tttt");
    }

    [Test]
    public async Task TwoLongNamesWithTheSamePrefixGetDifferentNames()
    {
        var first = EnumConstraintName.For(new string('t', 40), new string('c', 40) + "1");
        var second = EnumConstraintName.For(new string('t', 40), new string('c', 40) + "2");

        await Assert.That(first).IsNotEqualTo(second);
    }

    [Test]
    public async Task TheSameInputsGiveTheSameName()
    {
        await Assert
            .That(EnumConstraintName.For(new string('t', 70), "status"))
            .IsEqualTo(EnumConstraintName.For(new string('t', 70), "status"));
    }

    [Test]
    public async Task AMultiByteNameIsCutOnACharacterBoundaryWithinTheLimit()
    {
        var name = EnumConstraintName.For(new string('é', 40), new string('ç', 20));

        await Assert.That(Encoding.UTF8.GetByteCount(name)).IsLessThanOrEqualTo(63);
        await Assert.That(name).DoesNotContain("�");
    }

    [Test]
    public async Task ANameExactlyAtTheLimitIsKept()
    {
        var stem = new string('a', 63 - "_x_enum_check".Length);
        var name = EnumConstraintName.For(stem, "x");

        await Assert.That(name).IsEqualTo(stem + "_x_enum_check");
        await Assert.That(Encoding.UTF8.GetByteCount(name)).IsEqualTo(63);
    }

    /// <summary>The names are in users' databases, so one shortened name is pinned as a literal.</summary>
    [Test]
    public async Task AShortenedNameKeepsItsHash() =>
        await Assert
            .That(EnumConstraintName.For(new string('a', 41), "é" + new string('b', 20)))
            .IsEqualTo(new string('a', 41) + "__fab2285d_enum_check");
}
