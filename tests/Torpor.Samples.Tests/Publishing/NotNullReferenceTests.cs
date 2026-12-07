using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Testing.Publishing;

namespace Torpor.Samples.Tests.Publishing;

/// <summary>
/// NOT NULL references and a three-level chain (Publisher, Imprint, Book), over the fake database
/// (ADR-0008, Decisions 1, 5 and 6).
/// </summary>
public sealed class NotNullReferenceTests
{
    private static readonly Guid PublisherId = Guid.Parse("1f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid OtherPublisherId = Guid.Parse(
        "4f9619ff-8b86-d011-b42d-00c04fc964ff"
    );
    private static readonly Guid ImprintId = Guid.Parse("2f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid BookId = Guid.Parse("3f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    public async Task ANullForeignKeyOnANotNullMappingFailsHydrationNamingColumnAndField()
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([
            ("id", ImprintId),
            ("name", "Pocket"),
            ("publisher_id", null),
        ]);

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(() => session.Get<Imprint, Guid>(ImprintId))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Column publisher_id of imprints is NULL")
            .And.WithMessageContaining("field _publisher");
    }

    [Test]
    public async Task AnEmptyNotNullReferenceIsRefusedBeforeAnySqlIsSent()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();
        var imprint = new Imprint(ImprintId, "Pocket", new Publisher(PublisherId, "Acme"));

        imprint.LeaveUnassigned();
        session.Add(imprint);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("cannot be written")
            .And.WithMessageContaining("publisher_id");
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task AnInstanceSetUnderAnotherKeyIsRefusedBeforeTheInsert()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();
        var imprint = new Imprint(ImprintId, "Pocket", new Publisher(PublisherId, "Acme"));

        imprint.PointAtWithKey(new Publisher(PublisherId, "Acme"), OtherPublisherId);
        session.Add(imprint);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Imprint")
            .And.WithMessageContaining("_publisher")
            .And.WithMessageContaining(PublisherId.ToString())
            .And.WithMessageContaining(OtherPublisherId.ToString());
        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    [Test]
    public async Task AnInstanceSetUnderAnotherKeyIsRefusedBeforeTheUpdate()
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([
            ("id", ImprintId),
            ("name", "Pocket"),
            ("publisher_id", PublisherId),
        ]);

        await using var session = scenario.Factory.OpenSession();
        var imprint = session.Get<Imprint, Guid>(ImprintId)!;

        imprint.PointAtWithKey(new Publisher(PublisherId, "Acme"), OtherPublisherId);

        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_publisher")
            .And.WithMessageContaining(OtherPublisherId.ToString());
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    public async Task AThreeLevelChainIsInsertedRootFirstWhicheverEntityIsAddedFirst(int firstAdded)
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();
        var publisher = new Publisher(PublisherId, "Acme");
        var imprint = new Imprint(ImprintId, "Pocket", publisher);
        var book = new Book(BookId, "Dune", imprint);

        object[] entities = [book, imprint, publisher];

        // Rotates the add order: book-first, imprint-first or publisher-first.
        for (var index = 0; index < entities.Length; index++)
        {
            Add(session, entities[(index + firstAdded) % entities.Length]);
        }

        session.Flush();

        var sql = scenario.Database.Commands.Select(command => command.Sql).ToArray();

        await Assert.That(sql).Count().IsEqualTo(3);
        await Assert.That(sql[0]).StartsWith("INSERT INTO \"publishers\"");
        await Assert.That(sql[1]).StartsWith("INSERT INTO \"imprints\"");
        await Assert.That(sql[2]).StartsWith("INSERT INTO \"books\"");
    }

    [Test]
    public async Task AThreeLevelChainIsDeletedLeafFirst()
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([
            ("id", BookId),
            ("title", "Dune"),
            ("imprint_id", ImprintId),
        ]);
        scenario.Database.ReturnsRow([
            ("id", ImprintId),
            ("name", "Pocket"),
            ("publisher_id", PublisherId),
        ]);
        scenario.Database.ReturnsRow([("id", PublisherId), ("name", "Acme")]);

        await using var session = scenario.Factory.OpenSession();

        // Leaf first, so the trackers are created leaf first: only the ranks, not the creation
        // order, can put the parents' DELETEs last.
        var book = session.Get<Book, Guid>(BookId)!;
        var imprint = session.Get<Imprint, Guid>(ImprintId)!;
        var publisher = session.Get<Publisher, Guid>(PublisherId)!;

        session.Delete(publisher);
        session.Delete(imprint);
        session.Delete(book);
        session.Flush();

        var sql = scenario.Database.Commands.Skip(3).Select(command => command.Sql).ToArray();

        await Assert.That(sql).Count().IsEqualTo(3);
        await Assert.That(sql[0]).StartsWith("DELETE FROM \"books\"");
        await Assert.That(sql[1]).StartsWith("DELETE FROM \"imprints\"");
        await Assert.That(sql[2]).StartsWith("DELETE FROM \"publishers\"");
    }

    [Test]
    public async Task AddOfANewChildAttachesTheLoaderToAnIdOnlyReference()
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([("id", PublisherId), ("name", "Acme")]);

        await using var session = scenario.Factory.OpenSession();
        var imprint = new Imprint(ImprintId, "Pocket", new Publisher(PublisherId, "Other"));

        imprint.PointAt(PublisherId);

        // No session has seen the entity yet, so nothing can load the key it points at.
        await Assert
            .That(() => imprint.Publisher)
            .Throws<InvalidOperationException>()
            .WithMessageContaining("not tracked by a session");

        session.Add(imprint);

        await Assert.That(imprint.Publisher.Name).IsEqualTo("Acme");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands[0].Sql).StartsWith("SELECT");
    }

    private static void Add(ISession session, object entity)
    {
        switch (entity)
        {
            case Book book:
                session.Add(book);

                break;
            case Imprint imprint:
                session.Add(imprint);

                break;
            case Publisher publisher:
                session.Add(publisher);

                break;
        }
    }

    private static SessionScenario Scenario() =>
        new(catalog =>
        {
            catalog.Add<PublisherPersistence, Publisher, Guid, PublisherSnapshot>();
            catalog.Add<ImprintPersistence, Imprint, Guid, ImprintSnapshot>();
            catalog.Add<BookPersistence, Book, Guid, BookSnapshot>();
        });
}
