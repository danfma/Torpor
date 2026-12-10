using Torpor.Mapping;

namespace Torpor.Samples.Tests.CompositeKeys;

internal sealed class GroupMapping : ClassMapping<Group>
{
    public GroupMapping()
    {
        Schema("academic");
        Table("groups");
        Field<string>("_name");

        ComponentAsId<GroupKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Code).Column("code");
        });

        Version<int>("_version");
    }
}
