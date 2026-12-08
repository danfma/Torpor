using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Collections;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Shelving;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.ShelfFixtures;

namespace Torpor.Tests.Sessions;

/// <summary>
/// An Add the session refuses because of a collection leaves the entity as it was, whichever
/// collection refused (ADR-0009, Decision 2).
/// </summary>
public sealed class AttachLoadersAtomicityTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RefusedAddLeavesEarlierCollectionsOfTheEntityUnadopted(bool delete)
    {
        using var session = NewFactory().OpenSession();
        var owner = Shelf.Create(1);
        var intruder = Shelf.Create(2);
        var books = intruder.BooksField;

        session.Add(owner);

        // The owner's notes are its bag in this session: sharing them makes the second collection refuse.
        intruder.ShareNotesOf(owner);

        await Assert
            .That(() =>
            {
                if (delete)
                {
                    session.Delete(intruder);
                }
                else
                {
                    session.Add(intruder);
                }
            })
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("must not be shared by two owners");

        await Assert.That(intruder.BooksField).IsSameReferenceAs(books);
        await Assert.That(intruder.BooksField is PersistentBag<Book>).IsFalse();
    }

    [Test]
    public async Task AcceptedAddAdoptsEveryCollection()
    {
        using var session = NewFactory().OpenSession();
        var shelf = Shelf.Create(1);

        session.Add(shelf);

        await Assert.That(shelf.BooksField is PersistentBag<Book>).IsTrue();
        await Assert.That(shelf.NotesField is PersistentBag<Note>).IsTrue();
    }

    private static SessionFactory NewFactory() =>
        SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new RecordingBinder(),
                new ScriptedDataSource(new ScriptedDriver())
            )
            {
                WriteBatching = WriteBatching.None,
            },
            catalog =>
            {
                catalog.Add<ShelfPersistence, Shelf, int, ShelfSnapshot>();
                catalog.Add<BookPersistence, Book, int, BookSnapshot>();
                catalog.Add<NotePersistence, Note, int, NoteSnapshot>();
            }
        );
}
