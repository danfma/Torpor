using System;
using System.Collections.Generic;
using Torpor.Mapping;

namespace Torpor.Tests.Sessions.SchemaFixtures;

internal readonly record struct VaultKey(Guid TenantId, long Id);

internal readonly record struct DrawerKey(Guid TenantId, Guid Id);

/// <summary>A composite-keyed owner of a key-owning collection whose key shares a leaf with its child's (ADR-0026).</summary>
internal sealed class Vault
{
#pragma warning disable CS0649, CS0169, IDE0044
    private VaultKey _id;
    private IList<Drawer> _drawers = [];
#pragma warning restore CS0649, CS0169, IDE0044

    private Vault() { }
}

internal sealed class Drawer
{
#pragma warning disable CS0649, CS0169, CS0414, IDE0044
    private DrawerKey _id;
    private string _label = "";
#pragma warning restore CS0649, CS0169, CS0414, IDE0044

    private Drawer() { }
}

internal sealed class VaultMapping : ClassMapping<Vault>
{
    public VaultMapping()
    {
        Table("vaults");
        ComponentAsId<VaultKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Id).Column("id");
        });
        OneToMany<Drawer>("_drawers")
            .Key("tenant_id", "vault_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

internal sealed class DrawerMapping : ClassMapping<Drawer>
{
    public DrawerMapping()
    {
        Table("drawers");
        ComponentAsId<DrawerKey>("_id", key =>
        {
            key.Property(k => k.TenantId).Column("tenant_id");
            key.Property(k => k.Id).Column("id");
        });
        Field<string>("_label");
    }
}
