using System;

namespace Torpor.Samples.Tests.Labels;

/// <summary>An entity with nothing but its identifier: dirty checking has no field to compare.</summary>
public sealed class Label
{
    private readonly Guid _id;

    public Label(Guid id) => _id = id;

    private Label() { }

    public Guid Id => _id;
}
