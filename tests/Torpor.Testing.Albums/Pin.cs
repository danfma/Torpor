using System;
using Torpor.Testing.Albums.LazyLoading;

namespace Torpor.Testing.Albums;

/// <summary>A member of <see cref="Pinboard"/>, whose collection deletes orphans but does not persist.</summary>
public sealed class Pin
{
    private readonly Guid _id;
    private string _label;
    private LazyRef<Pinboard, Guid> _pinboard;

    public Pin(Guid id, string label)
    {
        _id = id;
        _label = label;
    }

    private Pin() => _label = "";

    public Guid Id => _id;

    public string Label => _label;

    public void PlaceOn(Pinboard pinboard) => _pinboard.Set(pinboard, pinboard.Id);
}
