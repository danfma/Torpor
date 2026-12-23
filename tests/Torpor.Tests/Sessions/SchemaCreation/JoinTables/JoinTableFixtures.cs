using System;
using System.Collections.Generic;
using Torpor.Mapping;

namespace Torpor.Tests.Sessions.SchemaCreation.JoinTables;

#pragma warning disable CS0649, IDE0044
internal sealed class JtArticle
{
    private readonly int _id;
    private IList<JtLabel> _labels = null!;

    private JtArticle() { }

    public int Id => _id;

    public IList<JtLabel> Labels => _labels;
}

internal sealed class JtLabel
{
    private readonly int _id;
    private IList<JtArticle> _articles = null!;

    private JtLabel() { }

    public int Id => _id;

    public IList<JtArticle> Articles => _articles;
}

internal readonly record struct JtShelfKey(int Branch, int Number);

internal readonly record struct JtBookKey(int Branch, string Isbn);

internal sealed class JtShelf
{
    private readonly JtShelfKey _id;
    private IList<JtBook> _books = null!;

    private JtShelf() { }

    public JtShelfKey Id => _id;

    public IList<JtBook> Books => _books;
}

internal sealed class JtBook
{
    private readonly JtBookKey _id;

    private JtBook() { }

    public JtBookKey Id => _id;
}

internal sealed class JtPerson
{
    private readonly Guid _id;
    private IList<JtPerson> _follows = null!;

    private JtPerson() { }

    public Guid Id => _id;

    public IList<JtPerson> Follows => _follows;
}

internal sealed class JtOrganization
{
    private readonly Guid _id;
    private IList<JtRole> _roles = null!;
    private IList<JtLabel> _labels = null!;

    private JtOrganization() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }

    public IList<JtRole> Roles => _roles;

    public IList<JtLabel> Labels => _labels;
}

internal sealed class JtRole
{
    private readonly Guid _id;

    private JtRole() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }
}

internal sealed class JtDepot
{
    private readonly JtShelfKey _id;
    private IList<JtBook> _stocked = null!;
    private IList<JtBook> _archived = null!;

    private JtDepot() { }

    public JtShelfKey Id => _id;

    public Guid Tenant { get; private set; }

    public IList<JtBook> Stocked => _stocked;

    public IList<JtBook> Archived => _archived;
}

#pragma warning restore CS0649, IDE0044

internal sealed class JtArticleMapping : ClassMapping<JtArticle>
{
    public JtArticleMapping()
    {
        Table("jt_articles");
        Id<int>("_id").Column("id");

        ManyToMany<JtLabel>("_labels")
            .Schema("jt_links")
            .Table("jt_article_labels")
            .Key("article_id")
            .ManyToMany("label_id");
    }
}

internal sealed class JtLabelMapping : ClassMapping<JtLabel>
{
    public JtLabelMapping()
    {
        Table("jt_labels");
        Id<int>("_id").Column("id");
        ManyToMany<JtArticle>("_articles").Inverse("_labels");
    }
}

internal sealed class JtShelfMapping : ClassMapping<JtShelf>
{
    public JtShelfMapping()
    {
        Table("jt_shelves");

        ComponentAsId<JtShelfKey>("_id", key =>
        {
            key.Property(k => k.Branch).Column("branch");
            key.Property(k => k.Number).Column("number");
        });

        ManyToMany<JtBook>("_books")
            .Table("jt_shelf_books")
            .Key("branch", "shelf")
            .ManyToMany("branch", "isbn");
    }
}

internal sealed class JtBookMapping : ClassMapping<JtBook>
{
    public JtBookMapping()
    {
        Table("jt_books");

        ComponentAsId<JtBookKey>("_id", key =>
        {
            key.Property(k => k.Branch).Column("branch");
            key.Property(k => k.Isbn).Column("isbn");
        });
    }
}

internal sealed class JtPersonMapping : ClassMapping<JtPerson>
{
    public JtPersonMapping()
    {
        Table("jt_people");
        Id<Guid>("_id").Column("id");

        ManyToMany<JtPerson>("_follows")
            .Table("jt_follows")
            .Key("follower_id")
            .ManyToMany("followed_id");
    }
}

internal sealed class JtOrganizationMapping : ClassMapping<JtOrganization>
{
    public JtOrganizationMapping()
    {
        Table("jt_organizations");
        Id<Guid>("_id").Column("id");
        TenantId(organization => organization.Tenant).Column("organization_tenant");

        ManyToMany<JtRole>("_roles")
            .Table("jt_organization_roles")
            .Key("organization_id")
            .ManyToMany("role_id")
            .TenantColumn("link_tenant");

        ManyToMany<JtLabel>("_labels")
            .Table("jt_regional_distribution_organization_certification_labels")
            .Key("regional_organization_id")
            .ManyToMany("certification_label_id");
    }
}

internal sealed class JtRoleMapping : ClassMapping<JtRole>
{
    public JtRoleMapping()
    {
        Table("jt_roles");
        Id<Guid>("_id").Column("id");
        TenantId(role => role.Tenant).Column("role_tenant");
    }
}

internal sealed class JtDepotMapping : ClassMapping<JtDepot>
{
    public JtDepotMapping()
    {
        Table("jt_depots");

        ComponentAsId<JtShelfKey>("_id", key =>
        {
            key.Property(k => k.Branch).Column("branch");
            key.Property(k => k.Number).Column("number");
        });

        TenantId(depot => depot.Tenant).Column("depot_tenant");

        ManyToMany<JtBook>("_stocked")
            .Table("jt_depot_stock")
            .Key("branch", "number")
            .ManyToMany("branch", "isbn");

        ManyToMany<JtBook>("_archived")
            .Table("jt_depot_archive")
            .Key("depot_branch", "depot_number")
            .ManyToMany("branch", "isbn");
    }
}
