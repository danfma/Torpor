// Torpor writes these members through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;
using System.Collections.Generic;

namespace Torpor.Samples.Tests.Binders;

/// <summary>An unversioned owner whose collection says <c>OptimisticLock(false)</c>: accepted, and nothing to increment.</summary>
public sealed class Shelf
{
    private Guid _id;
    private IList<Pamphlet> _items = new List<Pamphlet>();

    public Shelf(Guid id) => _id = id;

    private Shelf() { }

    public Guid Id => _id;

    public IList<Pamphlet> Items => _items;
}
