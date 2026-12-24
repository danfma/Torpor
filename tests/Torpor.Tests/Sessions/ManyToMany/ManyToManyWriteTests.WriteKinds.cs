using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>A flush walks the join kinds only when a type the session tracks owns a join table.</summary>
public sealed partial class ManyToManyWriteTests
{
    [Test]
    public async Task OnlyTheTrackerOfAnOwningSideDeclaresJoinRows()
    {
        var mappings = new MappingCatalog();

        mappings.Add<ArticlePersistence, Article, int, ArticleSnapshot>();
        mappings.Add<LabelPersistence, Label, int, LabelSnapshot>();
        mappings.Add<DossierPersistence, Dossier, int, DossierSnapshot>();

        var catalog = CompiledCatalog.Compile(
            mappings,
            new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), new NoopDataSource())
        );

        var trackers = new EntityTrackers(catalog, NoLoaderSession.Instance);
        var owner = trackers.For<Article>().PossibleWrites;
        var inverse = trackers.For<Label>().PossibleWrites;
        var both = trackers.For<Dossier>().PossibleWrites;

        await Assert.That(owner).IsEqualTo(WriteKindSet.EntityRows | WriteKindSet.JoinRows);

        await Assert.That(inverse).IsEqualTo(WriteKindSet.EntityRows);

        await Assert
            .That(both)
            .IsEqualTo(WriteKindSet.EntityRows | WriteKindSet.ElementRows | WriteKindSet.JoinRows);
    }

    [Test]
    public async Task AnOwnerTrackedAfterTheFirstFlushHasItsJoinRowWritten()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var label = new Label(7);

        session.Add(label);
        session.Flush();

        var article = new Article(1);

        article.Replace([label]);
        session.Add(article);
        session.Flush();

        await Assert.That(database.Statements).Contains($"{InsertLink} [1,7]");
    }

    [Test]
    public async Task AnOwnerOfElementAndJoinRowsHasBothWritten()
    {
        var database = new JoinDatabase();

        using var session = database.Open();

        var label = new Label(7);

        session.Add(label);
        session.Add(new Dossier(1, ["red"], [label]));
        session.Flush();

        await Assert
            .That(database.Statements)
            .IsEquivalentTo(
                [
                    """INSERT INTO "labels" ("id") VALUES ($1) [7]""",
                    """INSERT INTO "dossiers" ("id") VALUES ($1) [1]""",
                    """INSERT INTO "dossier_labels" ("dossier_id", "label_id") VALUES ($1, $2) [1,7]""",
                    """INSERT INTO "dossier_tags" ("dossier_id", "tag") VALUES ($1, $2) [1,red]""",
                ],
                CollectionOrdering.Matching
            );
    }
}
