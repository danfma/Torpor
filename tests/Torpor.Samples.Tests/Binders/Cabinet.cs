// Torpor writes these members through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;
using System.Collections.Generic;

namespace Torpor.Samples.Tests.Binders;

/// <summary>A tenant-scoped root versioned by a counter that owns the key of its drawers.</summary>
public sealed class Cabinet
{
    private Guid _id;
    private int _version;
    private IList<Drawer> _drawers = new List<Drawer>();

    public Cabinet(Guid id) => _id = id;

    private Cabinet() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }

    public int Version => _version;

    public IList<Drawer> Drawers => _drawers;
}
