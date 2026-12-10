// Torpor writes these members through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;

namespace Torpor.Samples.Tests.Binders;

/// <summary>A child with no member for its owner's key.</summary>
public sealed class Pamphlet
{
    private Guid _id;
    private string _text;

    public Pamphlet(Guid id, string text)
    {
        _id = id;
        _text = text;
    }

    private Pamphlet() => _text = "";

    public Guid Id => _id;

    public void Reword(string text) => _text = text;
}
