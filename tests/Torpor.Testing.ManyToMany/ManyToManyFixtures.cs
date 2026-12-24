using System;
using System.Collections.Generic;
using Torpor.Mapping;

namespace Torpor.Testing.ManyToMany;

public sealed class M2mCourse
{
    private readonly Guid _id;
    private string _title = "";
    private IList<M2mTag> _tags = [];

    private M2mCourse() { }

    public Guid Id => _id;

    public string Title => _title;

    public IList<M2mTag> Tags => _tags;
}

public sealed class M2mTag
{
    private readonly Guid _id;
    private string _title = "";
    private int _rank;
    private IList<M2mCourse> _courses = [];

    private M2mTag() { }

    public M2mTag(Guid id, string title)
    {
        _id = id;
        _title = title;
    }

    public Guid Id => _id;

    public string Title
    {
        get => _title;
        set => _title = value;
    }

    public int Rank => _rank;

    public IList<M2mCourse> Courses => _courses;
}

/// <summary>A tenant's entity linked to global tags.</summary>
public sealed class M2mAccount
{
    private readonly Guid _id;
    private IList<M2mTag> _tags = [];

    private M2mAccount() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }

    public IList<M2mTag> Tags => _tags;

    public void Replace(IList<M2mTag> tags) => _tags = tags;
}

public sealed class M2mProject
{
    private readonly Guid _id;
    private IList<M2mMember> _members = [];

    private M2mProject() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }

    public IList<M2mMember> Members => _members;
}

public sealed class M2mMember
{
    private readonly Guid _id;
    private string _name = "";
    private IList<M2mProject> _projects = [];

    private M2mMember() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }

    public string Name => _name;

    public IList<M2mProject> Projects => _projects;
}

/// <summary>A collection of each kind, so a many-to-many loader's slot differs from its edge.</summary>
public sealed class M2mClub
{
    private readonly Guid _id;
    private IList<M2mBadge> _badges = [];
    private IList<M2mTag> _tags = [];
    private IList<M2mCourse> _courses = [];
    private IList<string> _notes = [];

    private M2mClub() { }

    public Guid Id => _id;

    public IList<M2mBadge> Badges => _badges;

    public IList<M2mTag> Tags => _tags;

    public IList<M2mCourse> Courses => _courses;

    public IList<string> Notes => _notes;
}

public sealed class M2mBadge
{
    private readonly Guid _id;

    private M2mBadge() { }

    public Guid Id => _id;
}

public enum M2mRegion
{
    North = 1,
    South = 2,
}

public readonly record struct M2mRouteKey(M2mRegion Region, int Number);

public readonly record struct M2mStopKey(string Zone, int Code);

public sealed class M2mRoute
{
    private readonly M2mRouteKey _id;
    private IList<M2mStop> _stops = [];

    private M2mRoute() { }

    public M2mRouteKey Id => _id;

    public IList<M2mStop> Stops => _stops;
}

public sealed class M2mStop
{
    private readonly M2mStopKey _id;
    private string _name = "";

    private M2mStop() { }

    public M2mStopKey Id => _id;

    public string Name => _name;
}

public readonly record struct M2mShelfKey(int Branch, int Number);

public readonly record struct M2mBookKey(int Branch, int Isbn);

/// <summary>Both keys start with the branch, which the join table holds once.</summary>
public sealed class M2mShelf
{
    private readonly M2mShelfKey _id;
    private IList<M2mBook> _books = [];

    private M2mShelf() { }

    public M2mShelfKey Id => _id;

    public IList<M2mBook> Books => _books;
}

public sealed class M2mBook
{
    private readonly M2mBookKey _id;
    private string _title = "";

    private M2mBook() { }

    public M2mBookKey Id => _id;

    public string Title => _title;
}

internal sealed class M2mCourseMapping : ClassMapping<M2mCourse>
{
    public M2mCourseMapping()
    {
        Table("m2m_courses");
        Id<Guid>("_id").Column("id");
        Field<string>("_title").Column("title");

        // The join table names its owner column "id", which the target's own key column is named too.
        ManyToMany<M2mTag>("_tags")
            .Table("m2m_course_tags")
            .Key("id")
            .ManyToMany("tag_id")
            .BatchSize(10);
    }
}

internal sealed class M2mTagMapping : ClassMapping<M2mTag>
{
    public M2mTagMapping()
    {
        Table("m2m_tags");
        Id<Guid>("_id").Column("id");
        Field<string>("_title").Column("title");
        Field<int>("_rank").Column("rank");
        ManyToMany<M2mCourse>("_courses").Inverse("_tags");
    }
}

internal sealed class M2mAccountMapping : ClassMapping<M2mAccount>
{
    public M2mAccountMapping()
    {
        Table("m2m_accounts");
        Id<Guid>("_id").Column("id");
        TenantId(account => account.Tenant).Column("tenant_id");

        ManyToMany<M2mTag>("_tags")
            .Table("m2m_account_tags")
            .Key("account_id")
            .ManyToMany("tag_id")
            .BatchSize(10);
    }
}

internal sealed class M2mProjectMapping : ClassMapping<M2mProject>
{
    public M2mProjectMapping()
    {
        Table("m2m_projects");
        Id<Guid>("_id").Column("id");
        TenantId(project => project.Tenant).Column("tenant_id");

        ManyToMany<M2mMember>("_members")
            .Table("m2m_project_members")
            .Key("project_id")
            .ManyToMany("member_id")
            .BatchSize(10);
    }
}

internal sealed class M2mMemberMapping : ClassMapping<M2mMember>
{
    public M2mMemberMapping()
    {
        Table("m2m_members");
        Id<Guid>("_id").Column("id");
        TenantId(member => member.Tenant).Column("member_tenant");
        Field<string>("_name").Column("name");
        ManyToMany<M2mProject>("_projects").Inverse("_members");
    }
}

internal sealed class M2mRouteMapping : ClassMapping<M2mRoute>
{
    public M2mRouteMapping()
    {
        Table("m2m_routes");

        ComponentAsId<M2mRouteKey>("_id", key =>
        {
            key.Property(k => k.Region).Column("region").AsNativeEnum("m2m_region");
            key.Property(k => k.Number).Column("number");
        });

        ManyToMany<M2mStop>("_stops")
            .Table("m2m_route_stops")
            .Key("region", "number")
            .ManyToMany("zone", "code")
            .BatchSize(10);
    }
}

internal sealed class M2mStopMapping : ClassMapping<M2mStop>
{
    public M2mStopMapping()
    {
        Table("m2m_stops");

        ComponentAsId<M2mStopKey>("_id", key =>
        {
            key.Property(k => k.Zone).Column("zone");
            key.Property(k => k.Code).Column("code");
        });

        Field<string>("_name").Column("name");
    }
}

internal sealed class M2mShelfMapping : ClassMapping<M2mShelf>
{
    public M2mShelfMapping()
    {
        Table("m2m_shelves");

        ComponentAsId<M2mShelfKey>("_id", key =>
        {
            key.Property(k => k.Branch).Column("branch");
            key.Property(k => k.Number).Column("number");
        });

        ManyToMany<M2mBook>("_books")
            .Table("m2m_shelf_books")
            .Key("branch", "shelf")
            .ManyToMany("branch", "isbn")
            .BatchSize(10);
    }
}

internal sealed class M2mBookMapping : ClassMapping<M2mBook>
{
    public M2mBookMapping()
    {
        Table("m2m_books");

        ComponentAsId<M2mBookKey>("_id", key =>
        {
            key.Property(k => k.Branch).Column("branch");
            key.Property(k => k.Isbn).Column("isbn");
        });

        Field<string>("_title").Column("title");
    }
}

internal sealed class M2mClubMapping : ClassMapping<M2mClub>
{
    public M2mClubMapping()
    {
        Table("m2m_clubs");
        Id<Guid>("_id").Column("id");
        OneToMany<M2mBadge>("_badges").Key("club_id").Cascade(Cascade.All | Cascade.DeleteOrphans);

        ManyToMany<M2mTag>("_tags")
            .Table("m2m_club_tags")
            .Key("club_id")
            .ManyToMany("tag_id")
            .BatchSize(10);

        ManyToMany<M2mCourse>("_courses")
            .Table("m2m_club_courses")
            .Key("club_id")
            .ManyToMany("course_id")
            .BatchSize(10);

        Bag<string>("_notes").Table("m2m_club_notes").Key("club_id").Element(e => e.Column("note"));
    }
}

internal sealed class M2mBadgeMapping : ClassMapping<M2mBadge>
{
    public M2mBadgeMapping()
    {
        Table("m2m_badges");
        Id<Guid>("_id").Column("id");
    }
}
