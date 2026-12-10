// Torpor writes these members through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;

namespace Torpor.Samples.Tests.Binders;

/// <summary>A tenant-scoped child of a cabinet.</summary>
public sealed class Drawer
{
    private Guid _id;

    public Drawer(Guid id) => _id = id;

    private Drawer() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }
}
