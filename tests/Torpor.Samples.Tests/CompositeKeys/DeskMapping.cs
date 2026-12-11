using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing.Classes;

namespace Torpor.Samples.Tests.CompositeKeys;

/// <summary>A full reference to a composite key (ADR-0022, ADR-0026): generated, refused by the catalog.</summary>
internal sealed class DeskMapping : ClassMapping<Desk>
{
    public DeskMapping()
    {
        Schema("campus");
        Table("desks");
        Id<Guid>("_id");
        ManyToOne<ClassGroup, ClassGroupKey>("_group").Columns("group_tenant_id", "group_id");
    }
}
