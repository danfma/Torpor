using System;
using System.Collections.Generic;
using Torpor.Mapping;

namespace Torpor.Testing.ManyToMany;

/// <summary>A versioned entity that links others of its own type.</summary>
public sealed class M2mPerson
{
    private readonly Guid _id;
    private int _version;
    private IList<M2mPerson> _friends = [];
    private IList<M2mPerson> _followers = [];

    private M2mPerson() { }

    public M2mPerson(Guid id) => _id = id;

    public Guid Id => _id;

    public int Version => _version;

    public IList<M2mPerson> Friends => _friends;

    public IList<M2mPerson> Followers => _followers;

    public void Replace(IList<M2mPerson> friends) => _friends = friends;
}

/// <summary>The root of a hierarchy, which links tags on every row.</summary>
public class M2mAsset
{
    private readonly Guid _id;
    private IList<M2mTag> _tags = [];

    protected M2mAsset() { }

    public M2mAsset(Guid id) => _id = id;

    public Guid Id => _id;

    public IList<M2mTag> Tags => _tags;
}

public sealed class M2mLaptop : M2mAsset
{
    private M2mLaptop() { }

    public M2mLaptop(Guid id)
        : base(id) { }
}

/// <summary>Links one subtype of the hierarchy only.</summary>
public sealed class M2mKit
{
    private readonly Guid _id;
    private IList<M2mLaptop> _laptops = [];

    private M2mKit() { }

    public M2mKit(Guid id) => _id = id;

    public Guid Id => _id;

    public IList<M2mLaptop> Laptops => _laptops;
}

/// <summary>A versioned owner that saves its new tags and keeps its version when they change.</summary>
public sealed class M2mPlaylist
{
    private readonly Guid _id;
    private int _version;
    private IList<M2mTag> _tags = [];

    private M2mPlaylist() { }

    public M2mPlaylist(Guid id) => _id = id;

    public Guid Id => _id;

    public int Version => _version;

    public IList<M2mTag> Tags => _tags;
}

internal sealed class M2mPlaylistMapping : ClassMapping<M2mPlaylist>
{
    public M2mPlaylistMapping()
    {
        Table("m2m_playlists");
        Id<Guid>("_id").Column("id");
        Version<int>("_version").Column("version");

        ManyToMany<M2mTag>("_tags")
            .Table("m2m_playlist_tags")
            .Key("playlist_id")
            .ManyToMany("tag_id")
            .Cascade(Cascade.Persist)
            .OptimisticLock(false);
    }
}

internal sealed class M2mPersonMapping : ClassMapping<M2mPerson>
{
    public M2mPersonMapping()
    {
        Table("m2m_people");
        Id<Guid>("_id").Column("id");
        Version<int>("_version").Column("version");

        ManyToMany<M2mPerson>("_friends")
            .Table("m2m_friendships")
            .Key("person_id")
            .ManyToMany("friend_id")
            .BatchSize(10);

        ManyToMany<M2mPerson>("_followers").Inverse("_friends");
    }
}

internal sealed class M2mAssetMapping : ClassMapping<M2mAsset>
{
    public M2mAssetMapping()
    {
        Table("m2m_assets");
        Id<Guid>("_id").Column("id");
        Discriminator<string>("kind");
        DiscriminatorValue("asset");

        ManyToMany<M2mTag>("_tags")
            .Table("m2m_asset_tags")
            .Key("asset_id")
            .ManyToMany("tag_id")
            .BatchSize(10);
    }
}

internal sealed class M2mLaptopMapping : SubclassMapping<M2mLaptop>
{
    public M2mLaptopMapping() => DiscriminatorValue("laptop");
}

internal sealed class M2mKitMapping : ClassMapping<M2mKit>
{
    public M2mKitMapping()
    {
        Table("m2m_kits");
        Id<Guid>("_id").Column("id");

        ManyToMany<M2mLaptop>("_laptops")
            .Table("m2m_kit_laptops")
            .Key("kit_id")
            .ManyToMany("laptop_id")
            .BatchSize(10);
    }
}
