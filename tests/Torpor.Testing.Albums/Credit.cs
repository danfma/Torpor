using System;
using Torpor.Testing.Albums.LazyLoading;

namespace Torpor.Testing.Albums;

/// <summary>The grandchild of <see cref="Album"/>.</summary>
public sealed class Credit
{
    private readonly Guid _id;
    private string _name;
    private LazyRef<Track, Guid> _track;

    public Credit(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Credit() => _name = "";

    public Guid Id => _id;

    public string Name => _name;

    public void PlaceOn(Track track) => _track.Set(track, track.Id);
}
