using System;
using Torpor.Mapping;

namespace Torpor.Benchmarks.Tenancy;

public sealed class TenantNoteMapping : ClassMapping<TenantNote>
{
    public TenantNoteMapping()
    {
        Table("tenant_notes");
        Id<Guid>("<Id>k__BackingField");
        TenantId(note => note.Tenant);
        Property(note => note.Text);
    }
}
