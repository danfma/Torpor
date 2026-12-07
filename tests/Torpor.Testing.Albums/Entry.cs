using System;
using Torpor.Testing.Albums.LazyLoading;

namespace Torpor.Testing.Albums;

/// <summary>A member of <see cref="Playlist"/>, whose collection cascades Remove only.</summary>
public sealed class Entry
{
    private readonly Guid _id;
    private string _text;
    private LazyRef<Playlist, Guid> _playlist;

    public Entry(Guid id, string text)
    {
        _id = id;
        _text = text;
    }

    private Entry() => _text = "";

    public Guid Id => _id;

    public string Text => _text;

    public void PlaceOn(Playlist playlist) => _playlist.Set(playlist, playlist.Id);
}
