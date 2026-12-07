using System;
using System.Collections.Generic;

namespace Torpor.Testing.Albums;

/// <summary>The owner of one collection that cascades Remove and nothing else (ADR-0009): it persists nothing.</summary>
public sealed class Playlist
{
    private readonly Guid _id;
    private string _name;
    private IList<Entry> _entries = new List<Entry>();

    public Playlist(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Playlist() => _name = "";

    public Guid Id => _id;

    public string Name => _name;

    public IEnumerable<Entry> Entries => _entries;

    /// <summary>Sets both sides, as the domain must.</summary>
    public void AddEntry(Entry entry)
    {
        _entries.Add(entry);
        entry.PlaceOn(this);
    }
}
