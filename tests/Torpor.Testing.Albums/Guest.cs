using System;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Albums;

/// <summary>A member of a collection that cascades nothing.</summary>
public sealed class Guest
{
    private readonly Guid _id;
    private string _name;
    private Reference<Album, Guid> _album;

    public Guest(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Guest() => _name = "";

    public Guid Id => _id;

    public string Name => _name;

    public void PlaceOn(Album album) => _album = album;
}
