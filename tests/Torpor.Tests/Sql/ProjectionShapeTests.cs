using System;
using System.Threading.Tasks;
using Torpor.Sql;

namespace Torpor.Tests.Sql;

/// <summary>
/// The shape generated projection code declares (ADR-0006, Decision 7): each member's accepted
/// column names and whether it needs a column.
/// </summary>
public sealed class ProjectionShapeTests
{
    [Test]
    public async Task AShapeKeepsItsMembersInOrder()
    {
        var shape = ProjectionShape.Create(
            "Shop.OrderSummary",
            ProjectionMember.Needed("Id", "Id", "id"),
            ProjectionMember.Optional("PlacedAt", "PlacedAt", "placed_at")
        );

        await Assert.That(shape.ResultName).IsEqualTo("Shop.OrderSummary");
        await Assert.That(shape.MemberCount).IsEqualTo(2);
        await Assert.That(shape.MemberAt(0).IsNeeded).IsTrue();
        await Assert.That(shape.MemberAt(1).IsNeeded).IsFalse();
        await Assert.That(shape.MemberAt(1).Name).IsEqualTo("PlacedAt");
    }

    [Test]
    public async Task AMemberAcceptsItsNamesIgnoringCaseOrdinally()
    {
        var member = ProjectionMember.Needed("PlacedAt", "PlacedAt", "placed_at");

        await Assert.That(member.Accepts("placedat")).IsTrue();
        await Assert.That(member.Accepts("PLACED_AT")).IsTrue();
        await Assert.That(member.Accepts("placed")).IsFalse();
    }

    [Test]
    public async Task TwoMembersAcceptingTheSameNameAreRejected()
    {
        await Assert
            .That(() =>
                ProjectionShape.Create(
                    "Shop.User",
                    ProjectionMember.Needed("UserId", "UserId", "user_id"),
                    ProjectionMember.Needed("UserID", "UserID", "user_id")
                )
            )
            .Throws<ArgumentException>()
            .WithMessageContaining(
                "Members 'UserId' and 'UserID' of 'Shop.User' both accept column"
            );
    }

    [Test]
    public async Task AMemberWithoutANameOrAnAcceptedNameIsRejected()
    {
        await Assert.That(() => ProjectionMember.Needed(" ", "id")).Throws<ArgumentException>();
        await Assert.That(() => ProjectionMember.Needed("Id")).Throws<ArgumentException>();
        await Assert.That(() => ProjectionMember.Optional("Id", "")).Throws<ArgumentException>();
    }

    [Test]
    public async Task ANullInANonNullableMemberNamesTheMemberTheResultAndTheColumn()
    {
        var shape = ProjectionShape.Create(
            "Shop.OrderSummary",
            ProjectionMember.Needed("Total", "Total", "total")
        );

        var error = shape.NullInMember(0, "total");

        await Assert
            .That(error.Message)
            .IsEqualTo(
                "Column 'total' is NULL but member 'Total' of 'Shop.OrderSummary' is not nullable. "
                    + "Declare the member nullable, or leave the NULLs out in SQL."
            );
    }
}
