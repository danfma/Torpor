using System.Collections.Generic;
using Torpor.Mapping;
using Torpor.Testing.Kernel;

namespace Torpor.Tests.Sessions.CascadedElements;

/// <summary>A parent without element collections, whose parcels are persisted by cascade.</summary>
internal sealed class Consignment : IIdentified<int>
{
    private readonly IList<Parcel> _parcels = [];

    private Consignment() { }

    public Consignment(int id) => Id = id;

    public int Id { get; private set; }

    public void Pack(Parcel parcel)
    {
        parcel.PackInto(this);
        _parcels.Add(parcel);
    }
}

/// <summary>A child with an element collection, which a session first meets through the cascade.</summary>
internal sealed class Parcel
{
    private readonly IList<string> _marks = [];

    private Reference<Consignment, int> _consignment;

    private Parcel() { }

    public Parcel(int id) => Id = id;

    public int Id { get; private set; }

    public IList<string> Marks => _marks;

    public void PackInto(Consignment consignment) => _consignment = consignment;
}

internal sealed class ConsignmentMapping : ClassMapping<Consignment>
{
    public ConsignmentMapping()
    {
        Table("cascade_consignments");
        Id<int>("<Id>k__BackingField");
        OneToMany<Parcel>("_parcels").Inverse("_consignment").Cascade(Cascade.Persist);
    }
}

internal sealed class ParcelMapping : ClassMapping<Parcel>
{
    public ParcelMapping()
    {
        Table("cascade_parcels");
        Id<int>("<Id>k__BackingField");
        ManyToOne<Consignment, int>("_consignment");

        Bag<string>("_marks")
            .Table("cascade_parcel_marks")
            .Key("parcel_id")
            .Element(e => e.Column("mark"));
    }
}
