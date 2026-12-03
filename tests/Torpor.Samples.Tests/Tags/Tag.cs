using System;

namespace Torpor.Samples.Tests.Tags;

/// <summary>An entity mapped from the global namespace.</summary>
public sealed class Tag
{
    private readonly Guid _id;
    private readonly string _name;

    public Tag(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Tag() => _name = "";

    public Guid Id => _id;

    public string Name => _name;
}
