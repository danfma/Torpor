using Torpor.Mapping;

namespace Torpor.Tests.Sessions.ReadOnly;

internal sealed class CrateMapping : ClassMapping<Crate>
{
    public CrateMapping()
    {
        Table("crates");
        Id<int>("<Id>k__BackingField");
        Property(crate => crate.Label);
        OneToMany<Parcel>("_parcels").Inverse("_crate").Cascade(Cascade.All);
    }
}
