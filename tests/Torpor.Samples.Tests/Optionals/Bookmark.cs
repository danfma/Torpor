using System;

namespace Torpor.Samples.Tests.Optionals;

/// <summary>An entity with a nullable reference value object, read through a counting converter.</summary>
public sealed class Bookmark
{
    private readonly Guid _id;
    private readonly Slug? _slug;

    public Bookmark(Guid id, Slug? slug)
    {
        _id = id;
        _slug = slug;
    }

    private Bookmark() { }

    public Guid Id => _id;

    public Slug? Slug => _slug;
}
