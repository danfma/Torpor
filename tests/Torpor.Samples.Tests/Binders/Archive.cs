// Torpor writes these members through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;
using System.Collections.Generic;

namespace Torpor.Samples.Tests.Binders;

/// <summary>A root versioned by PostgreSQL's <c>xmin</c> that owns the key of its folios.</summary>
public sealed class Archive
{
    private Guid _id;
    private uint _rowVersion;
    private IList<Folio> _folios = new List<Folio>();

    public Archive(Guid id) => _id = id;

    private Archive() { }

    public Guid Id => _id;

    public uint RowVersion => _rowVersion;

    public IList<Folio> Folios => _folios;
}
