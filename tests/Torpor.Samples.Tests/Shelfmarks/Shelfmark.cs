using System;

namespace Torpor.Samples.Tests.Shelfmarks;

/// <summary>An entity whose text is stored marked by a converter from <c>string</c> to <c>string</c>.</summary>
public sealed class Shelfmark
{
    private readonly Guid _id;
    private readonly string _label;

    public Shelfmark(Guid id, string label)
    {
        _id = id;
        _label = label;
    }

    private Shelfmark() => _label = "";

    public Guid Id => _id;

    public string Label => _label;
}

/// <summary>What native SQL shows of a shelfmark.</summary>
/// <param name="Label">The label.</param>
public sealed record ShelfmarkLabel(string Label);
