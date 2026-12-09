// Torpor writes these members through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;
using System.Collections.Generic;

namespace Torpor.Samples.Tests.Binders;

/// <summary>A versioned child of a binder that owns the key of its own collection of marks.</summary>
public sealed class Sheet
{
    private Guid _id;
    private string _text;
    private int _version;
    private IList<Mark> _marks = new List<Mark>();

    public Sheet(Guid id, string text)
    {
        _id = id;
        _text = text;
    }

    private Sheet() => _text = "";

    public Guid Id => _id;

    public int Version => _version;

    public IList<Mark> Marks => _marks;

    public void Reword(string text) => _text = text;
}
