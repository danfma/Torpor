using System;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sql;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The two ways to create a many-to-one edge (ADR-0022, Decision 4): a full reference carries the
/// field that loads its target, a key-only member has none, and a descriptor can only name the first.
/// </summary>
public sealed class ManyToOneEdgeTests
{
    private static readonly EntityShape Shape = EntityShape.Create(
        TableName.From("orders"),
        ["id"],
        ["id"]
    );

    [Test]
    public async Task AFullReferenceWithoutItsFieldIsRefused()
    {
        await Assert
            .That(() => ManyToOneEdge.Reference(typeof(Customer), "customer_id", null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task AKeyOnlyEdgeGivenADeclaringTypeRefusesNone()
    {
        await Assert
            .That(() => ManyToOneEdge.KeyOnly(typeof(Customer), "customer_id", null!))
            .Throws<ArgumentNullException>();

        await Assert
            .That(() =>
                ManyToOneEdge.KeyOnly(typeof(Customer), KeyColumns.Of("customer_id"), null!)
            )
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task AKeyOnlyEdgeHasNoFieldAndAFullOneHasIt()
    {
        var field = ReferenceField.For<Order, Customer, int>(Read, Write);

        await Assert
            .That(ManyToOneEdge.KeyOnly(typeof(Customer), "customer_id").IsKeyOnly)
            .IsTrue();

        await Assert
            .That(ManyToOneEdge.Reference(typeof(Customer), "customer_id", field).IsKeyOnly)
            .IsFalse();
    }

    [Test]
    public async Task AnEdgeNeedsItsTargetAndItsColumn()
    {
        await Assert
            .That(() => ManyToOneEdge.KeyOnly(null!, "customer_id"))
            .Throws<ArgumentNullException>();

        await Assert
            .That(() => ManyToOneEdge.KeyOnly(typeof(Customer), " "))
            .Throws<ArgumentException>();

        await Assert.That(() => EntityAssociations.Create([default])).Throws<ArgumentException>();
    }

    [Test]
    public async Task ADescriptorThatPointsAtAKeyOnlyEdgeFailsWhenItIsValidated()
    {
        var associations = EntityAssociations.Create([
            ManyToOneEdge.KeyOnly(typeof(Customer), "customer_id"),
        ]);

        var descriptor = ManyToOneAssociation<Order, Customer>.Generated(Shape, 0, "Customer");

        await Assert
            .That(() => descriptor.Validate(Shape, associations))
            .Throws<ArgumentException>()
            .WithMessageContaining("holds only the key");
    }

    [Test]
    public async Task ADescriptorOfAnotherTargetOrAnotherMappingOrAnIndexOutOfRangeIsRefused()
    {
        var field = ReferenceField.For<Order, Customer, int>(Read, Write);

        var associations = EntityAssociations.Create([
            ManyToOneEdge.Reference(typeof(Customer), "customer_id", field),
        ]);

        await Assert
            .That(() =>
                ManyToOneAssociation<Order, Order>
                    .Generated(Shape, 0, "x")
                    .Validate(Shape, associations)
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("points to");
        await Assert
            .That(() =>
                ManyToOneAssociation<Order, Customer>
                    .Generated(Shape, 1, "x")
                    .Validate(Shape, associations)
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("1 references");
        await Assert
            .That(() =>
                ManyToOneAssociation<Order, Customer>
                    .Generated(Shape, 0, "x")
                    .Validate(
                        EntityShape.Create(TableName.From("other"), ["id"], ["id"]),
                        associations
                    )
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("another mapping");
    }

    private static bool Read(Order owner, out int key)
    {
        key = 0;

        return false;
    }

    private static void Write(Order owner, Customer target) { }

    private sealed class Customer;

    private sealed class Order;
}
