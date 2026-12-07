using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing.Tenancy;

namespace Torpor.Npgsql.Scenarios.Tenancy;

public sealed class TenantFolderMapping : ClassMapping<TenantFolder>
{
    public TenantFolderMapping()
    {
        Table("tenant_folders");
        Id<Guid>("<Id>k__BackingField");
        TenantId(folder => folder.Tenant);
        Property(folder => folder.Title);
        Version<int>("<Version>k__BackingField");
        OneToMany<TenantDocument>("_documents")
            .Inverse("_folder")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

public sealed class TenantDocumentMapping : ClassMapping<TenantDocument>
{
    public TenantDocumentMapping()
    {
        Table("tenant_documents");
        Id<Guid>("<Id>k__BackingField");
        TenantId(document => document.Tenant);
        Property(document => document.Title);
        ManyToOne<TenantFolder, Guid>("_folder");
    }
}
