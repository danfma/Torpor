using System;

namespace Torpor.Allocations.Tests;

/// <summary>
/// An entity whose version is the database's row version (<c>xmin</c>), which a write returns: the
/// shape of the stateless allocation test that proves a call holds the versions it gets back in a
/// pooled array, and allocates none for them.
/// </summary>
internal sealed class Stamp
{
    private readonly Guid _id;
    private string _label;
    private uint _rowVersion;

    public Stamp(Guid id, string label)
    {
        _id = id;
        _label = label;
    }

    // Used only by hydration, which writes every mapped field afterwards.
    private Stamp() => _label = "";

    public Guid Id => _id;

    public string Label => _label;

    public uint RowVersion => _rowVersion;
}
