using System;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Albums;

/// <summary>A member of a collection that cascades all, without orphan deletion.</summary>
public sealed class Review
{
    private readonly Guid _id;
    private string _text;
    private Reference<Album, Guid> _album;

    public Review(Guid id, string text)
    {
        _id = id;
        _text = text;
    }

    private Review() => _text = "";

    public Guid Id => _id;

    public string Text => _text;

    public void PlaceOn(Album album) => _album = album;
}
