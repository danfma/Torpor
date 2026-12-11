using System;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;

namespace Torpor.Tests.Sessions;

/// <summary>The association graph of an entity (ADR-0008, Decision 6).</summary>
public sealed class EntityAssociationsTests
{
    [Test]
    public async Task NoneHasNoEdges()
    {
        await Assert.That(EntityAssociations.None.IsEmpty).IsTrue();
        await Assert.That(EntityAssociations.None.ManyToOne.Length).IsEqualTo(0);
    }

    [Test]
    public async Task CreateWithoutEdgesIsNone()
    {
        await Assert.That(EntityAssociations.Create([])).IsSameReferenceAs(EntityAssociations.None);
    }

    [Test]
    public async Task CreateKeepsTheEdgesInDeclarationOrderAndCopiesThem()
    {
        var edges = new[]
        {
            ManyToOneEdge.KeyOnly(typeof(string), "a"),
            ManyToOneEdge.KeyOnly(typeof(int), "b"),
        };

        var associations = EntityAssociations.Create(edges);

        edges[0] = ManyToOneEdge.KeyOnly(typeof(Guid), "c");

        await Assert.That(associations.IsEmpty).IsFalse();
        await Assert.That(associations.ManyToOne[0].Target).IsEqualTo(typeof(string));
        await Assert.That(associations.ManyToOne[1].Target).IsEqualTo(typeof(int));
    }

    [Test]
    public async Task AnEdgeWithoutATargetIsRejected()
    {
        await Assert
            .That(() => EntityAssociations.Create([default]))
            .Throws<ArgumentException>()
            .WithMessageContaining("target");
    }
}
