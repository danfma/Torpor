using System;
using System.Collections.Generic;
using Torpor.Conversion;
using Torpor.Mapping;
using Torpor.Testing.Kernel;

namespace Torpor.Npgsql.Scenarios.CompositeKeys;

/// <summary>Tenant-first composite key for reference loading scenarios.</summary>
public readonly record struct CompRefGroupKey(Guid TenantId, Guid Id);

/// <summary>Target entity with a composite key (tenant_id, id).</summary>
public sealed class CompRefGroup : IIdentified<CompRefGroupKey>
{
    private readonly CompRefGroupKey _id;
    private string _name = "";

    private CompRefGroup() { }

    public CompRefGroup(CompRefGroupKey id, string name)
    {
        _id = id;
        _name = name;
    }

    public CompRefGroupKey Id => _id;

    public string Name => _name;

    public void Rename(string name) => _name = name;
}

internal sealed class CompRefGroupMapping : ClassMapping<CompRefGroup>
{
    public CompRefGroupMapping()
    {
        Table("comp_ref_groups");

        ComponentAsId<CompRefGroupKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Id).Column("id");
        });

        Field<string>("_name");
    }
}

/// <summary>Owner holding a required and a nullable full reference to a composite-key target.</summary>
public sealed class CompRefDesk : IIdentified<Guid>
{
    private readonly Guid _id;
    private readonly Reference<CompRefGroup, CompRefGroupKey> _secondaryGroup;

    private string _label = "";
    private Reference<CompRefGroup, CompRefGroupKey> _primaryGroup;

    private CompRefDesk() { }

    public CompRefDesk(Guid id, string label, CompRefGroup primaryGroup, CompRefGroup? secondary)
    {
        _id = id;
        _label = label;
        _primaryGroup = primaryGroup;
        _secondaryGroup = secondary;
    }

    public Guid Id => _id;

    public string Label => _label;

    public Reference<CompRefGroup, CompRefGroupKey> PrimaryGroup => _primaryGroup;

    public Reference<CompRefGroup, CompRefGroupKey> SecondaryGroup => _secondaryGroup;

    public void ReassignPrimary(CompRefGroupKey key) => _primaryGroup = key;
}

internal sealed class CompRefDeskMapping : ClassMapping<CompRefDesk>
{
    public CompRefDeskMapping()
    {
        Table("comp_ref_desks");
        Id<Guid>("_id");
        Field<string>("_label");

        ManyToOne<CompRefGroup, CompRefGroupKey>("_primaryGroup")
            .Columns("primary_tenant_id", "primary_group_id");

        ManyToOne<CompRefGroup?, CompRefGroupKey>("_secondaryGroup")
            .Columns("secondary_tenant_id", "secondary_group_id");
    }
}

/// <summary>Composite key for a seat sharing its <c>tenant_id</c> leaf with its reference.</summary>
public readonly record struct CompRefSeatKey(Guid TenantId, Guid Id);

/// <summary>Owner whose full composite reference shares <c>tenant_id</c> with its own key.</summary>
public sealed class CompRefSeat : IIdentified<CompRefSeatKey>
{
    private readonly CompRefSeatKey _id;
    private string _label = "";
    private Reference<CompRefGroup, CompRefGroupKey> _group;

    private CompRefSeat() { }

    public CompRefSeat(CompRefSeatKey id, string label, CompRefGroup group)
    {
        _id = id;
        _label = label;
        _group = group;
    }

    public CompRefSeatKey Id => _id;

    public string Label => _label;

    public Reference<CompRefGroup, CompRefGroupKey> Group => _group;
}

internal sealed class CompRefSeatMapping : ClassMapping<CompRefSeat>
{
    public CompRefSeatMapping()
    {
        Table("comp_ref_seats");

        ComponentAsId<CompRefSeatKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Id).Column("id");
        });

        Field<string>("_label");
        ManyToOne<CompRefGroup, CompRefGroupKey>("_group").Columns("tenant_id", "group_id");
    }
}

/// <summary>Converted value-object leaf for a composite key.</summary>
public readonly record struct CompRefCode
{
    private CompRefCode(string value) => Value = value;

    public string Value { get; }

    public static CompRefCode From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        return new CompRefCode(value);
    }

    public static implicit operator string(CompRefCode self) => self.Value;
}

public sealed class CompRefCodeConverter : IValueConverter<CompRefCode, string>
{
    public static string ToProvider(CompRefCode value) => value;

    public static CompRefCode FromProvider(string value) => CompRefCode.From(value);
}

/// <summary>Composite key carrying a converted leaf.</summary>
public readonly record struct CompRefConvertedKey(Guid TenantId, CompRefCode Code);

/// <summary>Target keyed by a composite key with a converted text leaf.</summary>
public sealed class CompRefConvertedTarget : IIdentified<CompRefConvertedKey>
{
    private readonly CompRefConvertedKey _id;
    private string _title = "";

    private CompRefConvertedTarget() { }

    public CompRefConvertedTarget(CompRefConvertedKey id, string title)
    {
        _id = id;
        _title = title;
    }

    public CompRefConvertedKey Id => _id;

    public string Title => _title;
}

internal sealed class CompRefConvertedTargetMapping : ClassMapping<CompRefConvertedTarget>
{
    public CompRefConvertedTargetMapping()
    {
        Table("comp_ref_converted_targets");

        ComponentAsId<CompRefConvertedKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Code).Column("code").ConvertedBy<CompRefCodeConverter, string>();
        });

        Field<string>("_title");
    }
}

/// <summary>Owner holding a full reference to a composite key with a converted leaf.</summary>
public sealed class CompRefConvertedOwner : IIdentified<Guid>
{
    private readonly Guid _id;
    private Reference<CompRefConvertedTarget, CompRefConvertedKey> _target;

    private CompRefConvertedOwner() { }

    public CompRefConvertedOwner(Guid id, CompRefConvertedTarget target)
    {
        _id = id;
        _target = target;
    }

    public Guid Id => _id;

    public Reference<CompRefConvertedTarget, CompRefConvertedKey> Target => _target;
}

internal sealed class CompRefConvertedOwnerMapping : ClassMapping<CompRefConvertedOwner>
{
    public CompRefConvertedOwnerMapping()
    {
        Table("comp_ref_converted_owners");
        Id<Guid>("_id");

        ManyToOne<CompRefConvertedTarget, CompRefConvertedKey>("_target")
            .Columns("target_tenant_id", "target_code");
    }
}

/// <summary>Native PostgreSQL enum used as a composite key leaf.</summary>
public enum CompRefStatus
{
    Pending,
    Active,
    Closed,
}

/// <summary>Composite key carrying a schema-qualified mixed-case native PostgreSQL enum leaf.</summary>
public readonly record struct CompRefEnumKey(CompRefStatus Status, int Seq);

/// <summary>Target keyed by a composite key whose first leaf is a native enum.</summary>
public sealed class CompRefEnumTarget : IIdentified<CompRefEnumKey>
{
    private readonly CompRefEnumKey _id;
    private string _note = "";

    private CompRefEnumTarget() { }

    public CompRefEnumTarget(CompRefEnumKey id, string note)
    {
        _id = id;
        _note = note;
    }

    public CompRefEnumKey Id => _id;

    public string Note => _note;
}

internal sealed class CompRefEnumTargetMapping : ClassMapping<CompRefEnumTarget>
{
    public CompRefEnumTargetMapping()
    {
        Table("comp_ref_enum_targets");

        ComponentAsId<CompRefEnumKey>("_id", key =>
        {
            key.Property(k => k.Status)
                .Column("status")
                .AsNativeEnum("comp_ref_enum_schema.OrderStatus");
            key.Property(k => k.Seq).Column("seq");
        });

        Field<string>("_note");
    }
}

/// <summary>Owner holding a full reference to a composite key with a native-enum leaf.</summary>
public sealed class CompRefEnumOwner : IIdentified<Guid>
{
    private readonly Guid _id;
    private Reference<CompRefEnumTarget, CompRefEnumKey> _target;

    private CompRefEnumOwner() { }

    public CompRefEnumOwner(Guid id, CompRefEnumTarget target)
    {
        _id = id;
        _target = target;
    }

    public Guid Id => _id;

    public Reference<CompRefEnumTarget, CompRefEnumKey> Target => _target;
}

internal sealed class CompRefEnumOwnerMapping : ClassMapping<CompRefEnumOwner>
{
    public CompRefEnumOwnerMapping()
    {
        Table("comp_ref_enum_owners");
        Id<Guid>("_id");

        ManyToOne<CompRefEnumTarget, CompRefEnumKey>("_target")
            .Columns("target_status", "target_seq");
    }
}

/// <summary>Composite key for a tenant-scoped entity whose tenant column is separate.</summary>
public readonly record struct CompRefScopedKey(string Region, int Seq);

/// <summary>Tenant-scoped target keyed by a composite key (region, seq).</summary>
public sealed class CompRefScopedTarget : IIdentified<CompRefScopedKey>
{
    private readonly CompRefScopedKey _id;
    private readonly string _name = "";

    private CompRefScopedTarget() { }

    public CompRefScopedTarget(CompRefScopedKey id, Guid tenantId, string name)
    {
        _id = id;
        TenantId = tenantId;
        _name = name;
    }

    public CompRefScopedKey Id => _id;

    public Guid TenantId { get; private set; }

    public string Name => _name;
}

internal sealed class CompRefScopedTargetMapping : ClassMapping<CompRefScopedTarget>
{
    public CompRefScopedTargetMapping()
    {
        Table("comp_ref_scoped_targets");

        ComponentAsId<CompRefScopedKey>("_id", key =>
        {
            key.Property(k => k.Region).Column("region");
            key.Property(k => k.Seq).Column("seq");
        });

        TenantId(target => target.TenantId).Column("tenant_id");
        Field<string>("_name");
    }
}

/// <summary>Tenant-scoped owner holding a full reference to a tenant-scoped composite-key target.</summary>
public sealed class CompRefScopedOwner : IIdentified<Guid>
{
    private readonly Guid _id;
    private readonly Reference<CompRefScopedTarget, CompRefScopedKey> _target;

    private CompRefScopedOwner() { }

    public CompRefScopedOwner(Guid id, Guid tenantId, CompRefScopedTarget target)
    {
        _id = id;
        TenantId = tenantId;
        _target = target;
    }

    public Guid Id => _id;

    public Guid TenantId { get; private set; }

    public Reference<CompRefScopedTarget, CompRefScopedKey> Target => _target;
}

internal sealed class CompRefScopedOwnerMapping : ClassMapping<CompRefScopedOwner>
{
    public CompRefScopedOwnerMapping()
    {
        Table("comp_ref_scoped_owners");
        Id<Guid>("_id");
        TenantId(owner => owner.TenantId).Column("tenant_id");

        ManyToOne<CompRefScopedTarget, CompRefScopedKey>("_target")
            .Columns("target_region", "target_seq");
    }
}

/// <summary>Second native PostgreSQL enum for mixed multi-cast composite key tests.</summary>
public enum CompRefMood
{
    Calm,
    Focused,
}

/// <summary>Composite key with an uncast first leaf and two distinct native-enum leaves.</summary>
public readonly record struct CompRefMultiEnumKey(int Seq, CompRefStatus Status, CompRefMood Mood);

/// <summary>Target keyed by an uncast integer leaf and two distinct native-enum leaves.</summary>
public sealed class CompRefMultiEnumTarget : IIdentified<CompRefMultiEnumKey>
{
    private readonly CompRefMultiEnumKey _id;
    private readonly string _note = "";

    private CompRefMultiEnumTarget() { }

    public CompRefMultiEnumTarget(CompRefMultiEnumKey id, string note)
    {
        _id = id;
        _note = note;
    }

    public CompRefMultiEnumKey Id => _id;

    public string Note => _note;
}

internal sealed class CompRefMultiEnumTargetMapping : ClassMapping<CompRefMultiEnumTarget>
{
    public CompRefMultiEnumTargetMapping()
    {
        Table("comp_ref_multi_enum_targets");

        ComponentAsId<CompRefMultiEnumKey>("_id", key =>
        {
            key.Property(k => k.Seq).Column("seq");
            key.Property(k => k.Status)
                .Column("status")
                .AsNativeEnum("comp_ref_enum_schema.OrderStatus");
            key.Property(k => k.Mood).Column("mood").AsNativeEnum("comp_ref_enum_schema.mood");
        });

        Field<string>("_note");
    }
}

/// <summary>Owner referencing a three-leaf composite key with mixed uncast and cast leaves.</summary>
public sealed class CompRefMultiEnumOwner : IIdentified<Guid>
{
    private readonly Guid _id;
    private readonly Reference<CompRefMultiEnumTarget, CompRefMultiEnumKey> _target;

    private CompRefMultiEnumOwner() { }

    public CompRefMultiEnumOwner(Guid id, CompRefMultiEnumTarget target)
    {
        _id = id;
        _target = target;
    }

    public Guid Id => _id;

    public Reference<CompRefMultiEnumTarget, CompRefMultiEnumKey> Target => _target;
}

internal sealed class CompRefMultiEnumOwnerMapping : ClassMapping<CompRefMultiEnumOwner>
{
    public CompRefMultiEnumOwnerMapping()
    {
        Table("comp_ref_multi_enum_owners");
        Id<Guid>("_id");

        ManyToOne<CompRefMultiEnumTarget, CompRefMultiEnumKey>("_target")
            .Columns("target_seq", "target_status", "target_mood");
    }
}

/// <summary>Tenant-scoped target keyed by a composite key with a native-enum leaf.</summary>
public sealed class CompRefEnumScopedTarget : IIdentified<CompRefEnumKey>
{
    private readonly CompRefEnumKey _id;
    private readonly string _note = "";

    private CompRefEnumScopedTarget() { }

    public CompRefEnumScopedTarget(CompRefEnumKey id, Guid tenantId, string note)
    {
        _id = id;
        TenantId = tenantId;
        _note = note;
    }

    public CompRefEnumKey Id => _id;

    public Guid TenantId { get; private set; }

    public string Note => _note;
}

internal sealed class CompRefEnumScopedTargetMapping : ClassMapping<CompRefEnumScopedTarget>
{
    public CompRefEnumScopedTargetMapping()
    {
        Table("comp_ref_enum_scoped_targets");

        ComponentAsId<CompRefEnumKey>("_id", key =>
        {
            key.Property(k => k.Status)
                .Column("status")
                .AsNativeEnum("comp_ref_enum_schema.OrderStatus");
            key.Property(k => k.Seq).Column("seq");
        });

        TenantId(target => target.TenantId).Column("tenant_id");
        Field<string>("_note");
    }
}

/// <summary>Tenant-scoped owner referencing a tenant-scoped native-enum composite-key target.</summary>
public sealed class CompRefEnumScopedOwner : IIdentified<Guid>
{
    private readonly Guid _id;
    private readonly Reference<CompRefEnumScopedTarget, CompRefEnumKey> _target;

    private CompRefEnumScopedOwner() { }

    public CompRefEnumScopedOwner(Guid id, Guid tenantId, CompRefEnumScopedTarget target)
    {
        _id = id;
        TenantId = tenantId;
        _target = target;
    }

    public Guid Id => _id;

    public Guid TenantId { get; private set; }

    public Reference<CompRefEnumScopedTarget, CompRefEnumKey> Target => _target;
}

internal sealed class CompRefEnumScopedOwnerMapping : ClassMapping<CompRefEnumScopedOwner>
{
    public CompRefEnumScopedOwnerMapping()
    {
        Table("comp_ref_enum_scoped_owners");
        Id<Guid>("_id");
        TenantId(owner => owner.TenantId).Column("tenant_id");

        ManyToOne<CompRefEnumScopedTarget, CompRefEnumKey>("_target")
            .Columns("target_status", "target_seq");
    }
}

/// <summary>Composite-key owner with a native-enum leaf and a batched one-to-many collection.</summary>
public sealed class CompRefEnumParent : IIdentified<CompRefEnumKey>
{
    private readonly CompRefEnumKey _id;
    private string _note = "";
    private IList<CompRefEnumItem> _items = new List<CompRefEnumItem>();

    private CompRefEnumParent() { }

    public CompRefEnumParent(CompRefEnumKey id, string note)
    {
        _id = id;
        _note = note;
    }

    public CompRefEnumKey Id => _id;

    public string Note => _note;

    public IList<CompRefEnumItem> Items => _items;
}

internal sealed class CompRefEnumParentMapping : ClassMapping<CompRefEnumParent>
{
    public CompRefEnumParentMapping()
    {
        Table("comp_ref_enum_parents");

        ComponentAsId<CompRefEnumKey>("_id", key =>
        {
            key.Property(k => k.Status)
                .Column("status")
                .AsNativeEnum("comp_ref_enum_schema.OrderStatus");
            key.Property(k => k.Seq).Column("seq");
        });

        Field<string>("_note");
        OneToMany<CompRefEnumItem>("_items").Inverse("_parent").BatchSize(4);
    }
}

/// <summary>Child item owned by a <see cref="CompRefEnumParent"/> with a native-enum composite FK.</summary>
public sealed class CompRefEnumItem : IIdentified<Guid>
{
    private readonly Guid _id;
    private Reference<CompRefEnumParent, CompRefEnumKey> _parent;
    private string _label = "";

    private CompRefEnumItem() { }

    public CompRefEnumItem(Guid id, CompRefEnumParent parent, string label)
    {
        _id = id;
        _parent = parent;
        _label = label;
    }

    public Guid Id => _id;

    public Reference<CompRefEnumParent, CompRefEnumKey> Parent => _parent;

    public string Label => _label;
}

internal sealed class CompRefEnumItemMapping : ClassMapping<CompRefEnumItem>
{
    public CompRefEnumItemMapping()
    {
        Table("comp_ref_enum_items");
        Id<Guid>("_id");

        ManyToOne<CompRefEnumParent, CompRefEnumKey>("_parent")
            .Columns("parent_status", "parent_seq");

        Field<string>("_label");
    }
}
