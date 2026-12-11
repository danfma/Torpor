using System;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Albums;

/// <summary>A member of <see cref="Playlist"/>, whose collection persists and deletes orphans but does not cascade Remove.</summary>
public sealed class Bookmark
{
    private readonly Guid _id;
    private string _note;
    private Reference<Playlist, Guid> _playlist;

    public Bookmark(Guid id, string note)
    {
        _id = id;
        _note = note;
    }

    private Bookmark() => _note = "";

    public Guid Id => _id;

    public string Note => _note;

    public void PlaceOn(Playlist playlist) => _playlist = playlist;
}
