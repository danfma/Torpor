using System;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Albums;

/// <summary>The grandchild of <see cref="Album"/>.</summary>
public sealed class Credit
{
    private readonly Guid _id;
    private string _name;
    private Reference<Track, Guid> _track;

    public Credit(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Credit() => _name = "";

    public Guid Id => _id;

    public string Name => _name;

    public void PlaceOn(Track track) => _track = track;
}
