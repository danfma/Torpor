using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sql;

namespace Torpor.Tests.Sessions;

public sealed class ElementCollectionEdgeTests
{
    [Test]
    public async Task TwoArgCreateForwardsToThreeArgAndHasCollectionsIncludesElementCollections()
    {
        var edge = TagEdge();
        var twoArg = EntityAssociations.Create([], []);
        var withElements = EntityAssociations.Create([], [], [edge]);

        await Assert.That(twoArg).IsSameReferenceAs(EntityAssociations.None);
        await Assert.That(twoArg.HasCollections).IsFalse();
        await Assert.That(twoArg.ElementCollections.Length).IsEqualTo(0);

        await Assert.That(withElements.IsEmpty).IsFalse();
        await Assert.That(withElements.HasCollections).IsTrue();
        await Assert.That(withElements.ElementCollections.Length).IsEqualTo(1);
        await Assert.That(withElements.ElementCollections[0].Collection).IsEqualTo("_tags");
    }

    [Test]
    public async Task CreateRejectsNullElementCollectionEdge()
    {
        await Assert
            .That(() => EntityAssociations.Create([], [], [null!]))
            .Throws<ArgumentException>();
    }

    private static ElementCollectionEdge<Owner, string> TagEdge() =>
        new(
            TableName.From("owner_tags"),
            KeyColumns.Of("owner_id"),
            [new ColumnDefinition("tag", typeof(string), isNullable: false)],
            "_tags",
            BatchSize.One,
            static owner => owner.Tags,
            static (reader, ordinals) => reader.GetString(ordinals[0]),
            static (value, sink) => sink.Add(value)
        );

    private sealed class Owner
    {
        public IList<string> Tags { get; } = [];
    }
}
