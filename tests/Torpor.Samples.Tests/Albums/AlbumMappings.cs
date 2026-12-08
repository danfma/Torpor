using System;
using Torpor.Mapping;
using Torpor.Testing.Albums;

namespace Torpor.Samples.Tests.Albums;

public sealed class AlbumMapping : ClassMapping<Album>
{
    public AlbumMapping()
    {
        Table("albums");
        Id<Guid>("_id");
        Field<string>("_title");
        OneToMany<Track>("_tracks").Inverse("_album").Cascade(Cascade.All | Cascade.DeleteOrphans);
        OneToMany<Review>("_reviews").Inverse("_album").Cascade(Cascade.All);
        OneToMany<Guest>("_guests").Inverse("_album").BatchSize(3);
    }
}

public sealed class TrackMapping : ClassMapping<Track>
{
    public TrackMapping()
    {
        Table("tracks");
        Id<Guid>("_id");
        Field<string>("_title");
        ManyToOne<Album, Guid>("_album");
        OneToMany<Credit>("_credits").Inverse("_track").Cascade(Cascade.All);
    }
}

public sealed class CreditMapping : ClassMapping<Credit>
{
    public CreditMapping()
    {
        Table("credits");
        Id<Guid>("_id");
        Field<string>("_name");
        ManyToOne<Track, Guid>("_track");
    }
}

public sealed class ReviewMapping : ClassMapping<Review>
{
    public ReviewMapping()
    {
        Table("reviews");
        Id<Guid>("_id");
        Field<string>("_text");
        ManyToOne<Album, Guid>("_album");
    }
}

public sealed class GuestMapping : ClassMapping<Guest>
{
    public GuestMapping()
    {
        Table("guests");
        Id<Guid>("_id");
        Field<string>("_name");
        ManyToOne<Album, Guid>("_album");
    }
}

public sealed class PlaylistMapping : ClassMapping<Playlist>
{
    public PlaylistMapping()
    {
        Table("playlists");
        Id<Guid>("_id");
        Field<string>("_name");
        OneToMany<Entry>("_entries").Inverse("_playlist").Cascade(Cascade.Remove);
        OneToMany<Bookmark>("_bookmarks")
            .Inverse("_playlist")
            .Cascade(Cascade.Persist | Cascade.DeleteOrphans);
    }
}

public sealed class EntryMapping : ClassMapping<Entry>
{
    public EntryMapping()
    {
        Table("entries");
        Id<Guid>("_id");
        Field<string>("_text");
        ManyToOne<Playlist, Guid>("_playlist");
    }
}

public sealed class BookmarkMapping : ClassMapping<Bookmark>
{
    public BookmarkMapping()
    {
        Table("bookmarks");
        Id<Guid>("_id");
        Field<string>("_note");
        ManyToOne<Playlist, Guid>("_playlist");
    }
}

public sealed class PinboardMapping : ClassMapping<Pinboard>
{
    public PinboardMapping()
    {
        Table("pinboards");
        Id<Guid>("_id");
        Field<string>("_name");
        OneToMany<Pin>("_pins").Inverse("_pinboard").Cascade(Cascade.DeleteOrphans);
    }
}

public sealed class PinMapping : ClassMapping<Pin>
{
    public PinMapping()
    {
        Table("pins");
        Id<Guid>("_id");
        Field<string>("_label");
        ManyToOne<Pinboard, Guid>("_pinboard");
    }
}
