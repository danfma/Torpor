using System;
using System.Collections.Generic;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.SchemaCreation;

#pragma warning disable CS0649, IDE0044
public sealed class Playlist
{
    private readonly Guid _id;
    private IList<Song> _songs = null!;

    private Playlist() { }

    public Guid Id => _id;

    public IList<Song> Songs => _songs;
}

public sealed class Song
{
    private readonly Guid _id;
    private IList<Playlist> _playlists = null!;

    private Song() { }

    public Guid Id => _id;

    public IList<Playlist> Playlists => _playlists;
}

public sealed class Walker
{
    private readonly Guid _id;
    private IList<Walker> _follows = null!;

    private Walker() { }

    public Guid Id => _id;

    public IList<Walker> Follows => _follows;
}

public sealed class Cooperative
{
    private readonly Guid _id;
    private IList<Certification> _certifications = null!;

    private Cooperative() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }

    public IList<Certification> Certifications => _certifications;
}

public sealed class Certification
{
    private readonly Guid _id;

    private Certification() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }
}

/// <summary>One module's catalog; its join table has the name of the other module's.</summary>
public sealed class NorthCatalog
{
    private readonly Guid _id;
    private IList<NorthItem> _items = null!;

    private NorthCatalog() { }

    public Guid Id => _id;

    public IList<NorthItem> Items => _items;
}

public sealed class NorthItem
{
    private readonly Guid _id;

    private NorthItem() { }

    public Guid Id => _id;
}

/// <summary>The other module's catalog.</summary>
public sealed class SouthCatalog
{
    private readonly Guid _id;
    private IList<SouthItem> _items = null!;

    private SouthCatalog() { }

    public Guid Id => _id;

    public IList<SouthItem> Items => _items;
}

public sealed class SouthItem
{
    private readonly Guid _id;

    private SouthItem() { }

    public Guid Id => _id;
}

#pragma warning restore CS0649, IDE0044

public sealed class PlaylistMapping : ClassMapping<Playlist>
{
    public PlaylistMapping()
    {
        Table("jts_playlists");
        Id<Guid>("_id").Column("id");

        ManyToMany<Song>("_songs")
            .Schema("jts_music")
            .Table("playlist_songs")
            .Key("playlist_id")
            .ManyToMany("song_id");
    }
}

public sealed class SongMapping : ClassMapping<Song>
{
    public SongMapping()
    {
        Table("jts_songs");
        Id<Guid>("_id").Column("id");
        ManyToMany<Playlist>("_playlists").Inverse("_songs");
    }
}

public sealed class WalkerMapping : ClassMapping<Walker>
{
    public WalkerMapping()
    {
        Table("jts_walkers");
        Id<Guid>("_id").Column("id");

        ManyToMany<Walker>("_follows")
            .Table("jts_follows")
            .Key("follower_id")
            .ManyToMany("followed_id");
    }
}

public sealed class CooperativeMapping : ClassMapping<Cooperative>
{
    public CooperativeMapping()
    {
        Table("jts_cooperatives");
        Id<Guid>("_id").Column("id");
        TenantId(cooperative => cooperative.Tenant).Column("cooperative_tenant");

        ManyToMany<Certification>("_certifications")
            .Table("jts_regional_distribution_cooperative_certification_links")
            .Key("regional_cooperative_id")
            .ManyToMany("granted_certification_id")
            .TenantColumn("link_tenant");
    }
}

public sealed class CertificationMapping : ClassMapping<Certification>
{
    public CertificationMapping()
    {
        Table("jts_certifications");
        Id<Guid>("_id").Column("id");
        TenantId(certification => certification.Tenant).Column("certification_tenant");
    }
}

public sealed class NorthCatalogMapping : ClassMapping<NorthCatalog>
{
    public NorthCatalogMapping()
    {
        Schema("jts_north");
        Table("catalogs");
        Id<Guid>("_id").Column("id");

        ManyToMany<NorthItem>("_items")
            .Schema("jts_north")
            .Table("catalog_items")
            .Key("catalog_id")
            .ManyToMany("item_id");
    }
}

public sealed class NorthItemMapping : ClassMapping<NorthItem>
{
    public NorthItemMapping()
    {
        Schema("jts_north");
        Table("items");
        Id<Guid>("_id").Column("id");
    }
}

public sealed class SouthCatalogMapping : ClassMapping<SouthCatalog>
{
    public SouthCatalogMapping()
    {
        Schema("jts_south");
        Table("catalogs");
        Id<Guid>("_id").Column("id");

        ManyToMany<SouthItem>("_items")
            .Schema("jts_south")
            .Table("catalog_items")
            .Key("catalog_id")
            .ManyToMany("item_id");
    }
}

public sealed class SouthItemMapping : ClassMapping<SouthItem>
{
    public SouthItemMapping()
    {
        Schema("jts_south");
        Table("items");
        Id<Guid>("_id").Column("id");
    }
}
