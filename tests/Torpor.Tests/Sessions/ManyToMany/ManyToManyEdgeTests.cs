using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Associations;
using Torpor.Sql;

namespace Torpor.Tests.Sessions.ManyToMany;

public sealed class ManyToManyEdgeTests
{
    [Test]
    public async Task AnEdgeMakesTheAssociationsNotEmptyAndAmongTheCollections()
    {
        var associations = EntityAssociations.Create([], [], [], [Edge()]);

        await Assert.That(associations.IsEmpty).IsFalse();
        await Assert.That(associations.HasCollections).IsTrue();
        await Assert.That(associations.ManyToMany.Length).IsEqualTo(1);
    }

    [Test]
    public async Task ANullEdgeIsRefused() =>
        await Assert
            .That(() => EntityAssociations.Create([], [], [], [null!]))
            .Throws<ArgumentException>()
            .WithMessageContaining("cannot be null");

    [Test]
    [Arguments(Cascade.Remove)]
    [Arguments(Cascade.DeleteOrphans)]
    [Arguments(Cascade.All)]
    public async Task ACascadeThatWouldDeleteSharedTargetsIsRefused(Cascade cascade) =>
        await Assert.That(() => Edge(cascade)).Throws<ArgumentException>();

    [Test]
    public async Task AnIncompleteBatchSizeIsRefused() =>
        await Assert.That(() => Edge(batchSize: default(BatchSize))).Throws<ArgumentException>();

    [Test]
    [Arguments("Keys repeat. (Parameter 'keys')", "Keys repeat")]
    [Arguments("Keys repeat. Arg_ParamName_Name, keys", "Keys repeat. Arg_ParamName_Name, keys")]
    public async Task TheReasonOfACatalogErrorDropsOnlyTheParameterSuffix(
        string message,
        string reason
    ) =>
        await Assert.That(ManyToManyEdges.ReasonOf(new WordedException(message))).IsEqualTo(reason);

    private static ManyToManyEdge Edge(
        Cascade cascade = Cascade.None,
        BatchSize? batchSize = null
    ) =>
        ManyToManyEdge.Owning(
            typeof(Label),
            "_labels",
            CollectionFieldReader.For<Article, Label>(static _ => new List<Label>()),
            batchSize ?? BatchSize.One,
            TableName.From("article_labels"),
            KeyColumns.Of("article_id"),
            KeyColumns.Of("label_id"),
            cascade: cascade
        );

    private sealed class WordedException(string message) : ArgumentException("", "keys")
    {
        public override string Message => message;
    }
}
