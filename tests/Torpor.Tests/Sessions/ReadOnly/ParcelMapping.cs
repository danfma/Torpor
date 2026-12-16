using Torpor.Mapping;

namespace Torpor.Tests.Sessions.ReadOnly;

internal sealed class ParcelMapping : ClassMapping<Parcel>
{
    public ParcelMapping()
    {
        Table("parcels");
        Id<int>("<Id>k__BackingField");
        Property(parcel => parcel.Label);
        ManyToOne<Crate, int>("_crate");
    }
}
