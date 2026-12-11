using Torpor.Mapping;
using Torpor.Testing.Publishing.Classes;

namespace Torpor.Npgsql.Scenarios.CompositeKeys;

/// <summary>A class group with a tenant-first key, versioned by a counter, with both collection forms (ADR-0026).</summary>
public sealed class ClassGroupMapping : ClassMapping<ClassGroup>
{
    public ClassGroupMapping()
    {
        Schema("academic");
        Table("class_groups");

        ComponentAsId<ClassGroupKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Id).Column("id");
        });

        Field<string>("_name");
        Version<int>("_version");

        OneToMany<Seat>("_seats")
            .Inverse("_classGroup")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            .BatchSize(5);

        OneToMany<StaffLink>("_staff")
            .Key("tenant_id", "class_group_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            .BatchSize(5);
    }
}

/// <summary>An entity with a natural text key under a tenant (ADR-0026).</summary>
public sealed class SubjectMapping : ClassMapping<Subject>
{
    public SubjectMapping()
    {
        Schema("academic");
        Table("subjects");

        ComponentAsId<SubjectKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Code).Column("code");
        });

        Field<string>("_title");
    }
}

/// <summary>A seat whose key and two references are composite and share the <c>tenant_id</c> column (ADR-0026).</summary>
public sealed class SeatMapping : ClassMapping<Seat>
{
    public SeatMapping()
    {
        Schema("academic");
        Table("seats");

        ComponentAsId<SeatKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Id).Column("id");
        });

        Field<string>("_label");
        ManyToOne<ClassGroup, ClassGroupKey>("_classGroup").Columns("tenant_id", "class_group_id");
        ManyToOne<Subject?, SubjectKey>("_subject").Columns("tenant_id", "subject_code");
    }
}

/// <summary>A child of a key-owning collection that maps its own <c>tenant_id</c> and not its owner (ADR-0019, ADR-0026).</summary>
public sealed class StaffLinkMapping : ClassMapping<StaffLink>
{
    public StaffLinkMapping()
    {
        Schema("academic");
        Table("staff_links");

        ComponentAsId<StaffLinkKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Id).Column("id");
        });

        Field<string>("_role");
    }
}
