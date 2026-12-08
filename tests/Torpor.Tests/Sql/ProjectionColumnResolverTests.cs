using System;
using System.Threading.Tasks;
using Torpor.Sql;

namespace Torpor.Tests.Sql;

/// <summary>
/// How a result's columns are matched to a projection's members (ADR-0006, Decisions 7 and 8, D6):
/// by member name or snake_case name ignoring case, an extra column throws, a needed member without
/// a column throws, and an optional one is absent.
/// </summary>
public sealed class ProjectionColumnResolverTests
{
    private static readonly ProjectionShape Shape = ProjectionShape.Create(
        "Shop.OrderSummary",
        ProjectionMember.Needed("Id", "Id", "id"),
        ProjectionMember.Needed("PlacedAt", "PlacedAt", "placed_at"),
        ProjectionMember.Optional("Notes", "Notes", "notes")
    );

    [Test]
    public async Task EachMemberTakesTheColumnOfOneOfItsNames()
    {
        var map = ProjectionColumnResolver.Resolve(Shape, ["NOTES", "placed_at", "id"]);

        await Assert.That(map[0]).IsEqualTo(2);
        await Assert.That(map[1]).IsEqualTo(1);
        await Assert.That(map[2]).IsEqualTo(0);
        await Assert.That(map.Has(2)).IsTrue();
    }

    [Test]
    public async Task AnOptionalMemberWithoutAColumnIsAbsent()
    {
        var map = ProjectionColumnResolver.Resolve(Shape, ["id", "PlacedAt"]);

        await Assert.That(map.Has(0)).IsTrue();
        await Assert.That(map.Has(1)).IsTrue();
        await Assert.That(map.Has(2)).IsFalse();
    }

    [Test]
    public async Task ANeededMemberWithoutAColumnThrowsNamingItAndTheReturnedColumns()
    {
        await Assert
            .That(() => ProjectionColumnResolver.Resolve(Shape, ["id", "notes"]))
            .Throws<InvalidOperationException>()
            .WithMessage(
                "The result has no column for 'PlacedAt' of 'Shop.OrderSummary' (returned: id, notes). "
                    + "A constructor parameter without a default, a required property and an init property each need a column: "
                    + "select it, or alias a column to the member's name or its snake_case form."
            );
    }

    [Test]
    public async Task AnExtraColumnThrowsNamingIt()
    {
        await Assert
            .That(() => ProjectionColumnResolver.Resolve(Shape, ["id", "placed_at", "totl"]))
            .Throws<InvalidOperationException>()
            .WithMessage(
                "Column 'totl' matches no member of 'Shop.OrderSummary' (members: Id, PlacedAt, Notes). "
                    + "Alias it to a member's name or its snake_case form, or leave it out of the select list."
            );
    }

    [Test]
    public async Task TwoColumnsOfOneMemberAreAmbiguous()
    {
        await Assert
            .That(() => ProjectionColumnResolver.Resolve(Shape, ["id", "placed_at", "PlacedAt"]))
            .Throws<InvalidOperationException>()
            .WithMessage(
                "Member 'PlacedAt' of 'Shop.OrderSummary' is ambiguous: result columns 'placed_at' (1) and 'PlacedAt' (2) both match it. "
                    + "Alias the columns so that only one has a name of that member."
            );
    }

    [Test]
    public async Task AShapeWithoutMembersAcceptsOnlyAnEmptyHeader()
    {
        var empty = ProjectionShape.Create("Shop.Nothing");

        _ = ProjectionColumnResolver.Resolve(empty, []);

        await Assert
            .That(() => ProjectionColumnResolver.Resolve(empty, ["id"]))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("matches no member");
    }
}
