using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Albums;

/// <summary>
/// The owner of two collections (ADR-0009): entries cascade Remove and nothing else, so they
/// persist nothing; bookmarks cascade Persist and delete orphans but not Remove.
/// </summary>
public sealed class Playlist : IIdentified<Guid>
{
    private readonly Guid _id;
    private string _name;
    private IList<Entry> _entries = new List<Entry>();
    private IList<Bookmark> _bookmarks = new List<Bookmark>();

    public Playlist(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Playlist() => _name = "";

    public Guid Id => _id;

    public string Name => _name;

    public IEnumerable<Entry> Entries => _entries;

    public IEnumerable<Bookmark> Bookmarks => _bookmarks;

    /// <summary>Sets both sides, as the domain must.</summary>
    public void AddEntry(Entry entry)
    {
        _entries.Add(entry);
        entry.PlaceOn(this);
    }

    /// <summary>Sets both sides, as the domain must.</summary>
    public void AddBookmark(Bookmark bookmark)
    {
        _bookmarks.Add(bookmark);
        bookmark.PlaceOn(this);
    }

    public void RemoveBookmark(Bookmark bookmark) => _bookmarks.Remove(bookmark);
}
