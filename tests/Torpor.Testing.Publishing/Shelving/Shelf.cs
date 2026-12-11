using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing.Shelving;

/// <summary>An owner of two collections, to observe what a refused Add leaves behind.</summary>
public sealed class Shelf : IIdentified<int>
{
    private IList<Book> _books = new List<Book>();
    private IList<Note> _notes = new List<Note>();

    private Shelf() { }

    public int Id { get; private set; }
    public IEnumerable<Book> Books => _books;
    public IEnumerable<Note> Notes => _notes;

    /// <summary>Gets the list the books field holds: the domain's own until a session adopts it.</summary>
    public object BooksField => _books;

    /// <summary>Gets the list the notes field holds.</summary>
    public object NotesField => _notes;

    public void ShareNotesOf(Shelf other) => _notes = other._notes;

    public static Shelf Create(int id) => new() { Id = id };
}

public sealed class Book
{
    private Reference<Shelf, int> _shelf;

    private Book() { }

    public int Id { get; private set; }

    public void PlaceIn(Shelf shelf) => _shelf = shelf;
}

public sealed class Note
{
    private Reference<Shelf, int> _shelf;

    private Note() { }

    public int Id { get; private set; }

    public void PlaceIn(Shelf shelf) => _shelf = shelf;
}
