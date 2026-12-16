using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// An owner that is neither versioned nor deletes its orphans, of a cascading collection of
/// parcels: the read-only tests' graph for a flush that has no version to bump and no orphan to
/// delete (ADR-0032, Decision 5), beside the versioned, orphan-deleting <see cref="Folio"/>.
/// </summary>
internal sealed class Crate : IIdentified<int>
{
    // Written by the generated persistence through [UnsafeAccessor], never by this class; the
    // session replaces the list with its own bag there, so the field keeps the interface type.
#pragma warning disable CS0649, IDE0044, CA1859
    private IList<Parcel> _parcels = new List<Parcel>();
#pragma warning restore CS0649, IDE0044, CA1859

    private Crate() { }

    public Crate(int id, string label)
    {
        Id = id;
        Label = label;
    }

    public int Id { get; private set; }

    public string Label { get; set; } = "";

    public IEnumerable<Parcel> Parcels => _parcels;

    public void Add(Parcel parcel)
    {
        _parcels.Add(parcel);
        parcel.PlaceIn(this);
    }
}
