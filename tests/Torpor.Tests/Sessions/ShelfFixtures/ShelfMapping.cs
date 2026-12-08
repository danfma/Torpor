using Torpor.Mapping;
using Torpor.Testing.Publishing.Shelving;

namespace Torpor.Tests.Sessions.ShelfFixtures;

internal sealed class ShelfMapping : ClassMapping<Shelf>
{
    public ShelfMapping()
    {
        Table("shelves");
        Id<int>("<Id>k__BackingField");
        OneToMany<Book>("_books").Inverse("_shelf").Cascade(Cascade.All);
        OneToMany<Note>("_notes").Inverse("_shelf").Cascade(Cascade.All);
    }
}

internal sealed class BookMapping : ClassMapping<Book>
{
    public BookMapping()
    {
        Table("books");
        Id<int>("<Id>k__BackingField");
        ManyToOne<Shelf, int>("_shelf");
    }
}

internal sealed class NoteMapping : ClassMapping<Note>
{
    public NoteMapping()
    {
        Table("notes");
        Id<int>("<Id>k__BackingField");
        ManyToOne<Shelf, int>("_shelf");
    }
}
