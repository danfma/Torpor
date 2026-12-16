using System;
using System.Collections.Generic;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Testing.Albums;

namespace Torpor.Samples.Tests.Albums;

/// <summary>
/// A session over the fake database with the albums domain registered, and the SQL and rows its
/// collection tests script and expect (ADR-0009).
/// </summary>
internal static class AlbumScenario
{
    public const string SelectAlbum = "SELECT \"id\", \"title\" FROM \"albums\" WHERE \"id\" = $1";

    public const string SelectTracksOfAlbum =
        "SELECT \"id\", \"title\", \"album_id\" FROM \"tracks\" WHERE \"album_id\" = $1";

    public const string SelectReviewsOfAlbum =
        "SELECT \"id\", \"text\", \"album_id\" FROM \"reviews\" WHERE \"album_id\" = $1";

    public const string SelectGuestsOfAlbum =
        "SELECT \"id\", \"name\", \"album_id\" FROM \"guests\" WHERE \"album_id\" = $1";

    public const string SelectGuestsOfAlbums =
        "SELECT \"id\", \"name\", \"album_id\" FROM \"guests\" WHERE \"album_id\" = ANY($1)";

    public const string SelectCreditsOfTrack =
        "SELECT \"id\", \"name\", \"track_id\" FROM \"credits\" WHERE \"track_id\" = $1";

    public const string SelectEntriesOfPlaylist =
        "SELECT \"id\", \"text\", \"playlist_id\" FROM \"entries\" WHERE \"playlist_id\" = $1";

    public const string SelectBookmarksOfPlaylist =
        "SELECT \"id\", \"note\", \"playlist_id\" FROM \"bookmarks\" WHERE \"playlist_id\" = $1";

    public const string SelectPinsOfPinboard =
        "SELECT \"id\", \"label\", \"pinboard_id\" FROM \"pins\" WHERE \"pinboard_id\" = $1";

    public const string InsertAlbum = "INSERT INTO \"albums\" (\"id\", \"title\") VALUES ($1, $2)";

    public const string InsertTrack =
        "INSERT INTO \"tracks\" (\"id\", \"title\", \"album_id\") VALUES ($1, $2, $3)";

    public const string InsertReview =
        "INSERT INTO \"reviews\" (\"id\", \"text\", \"album_id\") VALUES ($1, $2, $3)";

    public const string InsertGuest =
        "INSERT INTO \"guests\" (\"id\", \"name\", \"album_id\") VALUES ($1, $2, $3)";

    public const string InsertCredit =
        "INSERT INTO \"credits\" (\"id\", \"name\", \"track_id\") VALUES ($1, $2, $3)";

    public const string InsertBookmark =
        "INSERT INTO \"bookmarks\" (\"id\", \"note\", \"playlist_id\") VALUES ($1, $2, $3)";

    public const string DeletePlaylist = "DELETE FROM \"playlists\" WHERE \"id\" = $1";

    public const string DeleteBookmark = "DELETE FROM \"bookmarks\" WHERE \"id\" = $1";

    public const string DeletePin = "DELETE FROM \"pins\" WHERE \"id\" = $1";

    public const string DeleteAlbum = "DELETE FROM \"albums\" WHERE \"id\" = $1";

    public const string DeleteTrack = "DELETE FROM \"tracks\" WHERE \"id\" = $1";

    public const string DeleteReview = "DELETE FROM \"reviews\" WHERE \"id\" = $1";

    public const string DeleteCredit = "DELETE FROM \"credits\" WHERE \"id\" = $1";

    public static readonly Guid PlaylistId = Guid.Parse("c0000000-0000-0000-0000-000000000001");

    public static readonly Guid PinboardId = Guid.Parse("d0000000-0000-0000-0000-000000000001");

    public static readonly Guid OtherPinboardId = Guid.Parse(
        "d0000000-0000-0000-0000-000000000002"
    );

    public static readonly Guid AlbumId = Guid.Parse("a0000000-0000-0000-0000-000000000001");

    public static readonly Guid OtherAlbumId = Guid.Parse("a0000000-0000-0000-0000-000000000002");

    public static IReadOnlyList<string> TrackColumns => ["id", "title", "album_id"];

    public static IReadOnlyList<string> ReviewColumns => ["id", "text", "album_id"];

    public static IReadOnlyList<string> GuestColumns => ["id", "name", "album_id"];

    public static IReadOnlyList<string> CreditColumns => ["id", "name", "track_id"];

    public static IReadOnlyList<string> BookmarkColumns => ["id", "note", "playlist_id"];

    public static IReadOnlyList<string> PinColumns => ["id", "label", "pinboard_id"];

    public static IReadOnlyList<string> EntryColumns => ["id", "text", "playlist_id"];

    public static SessionScenario Open() => new(register: Register);

    public static Guid Id(int number) => new($"b0000000-0000-0000-0000-{number:D12}");

    public static (string Name, object? Value)[] AlbumRow(Guid id, string title) =>
        [("id", id), ("title", title)];

    public static (string Name, object? Value)[] TrackRow(Guid id, string title, Guid albumId) =>
        [("id", id), ("title", title), ("album_id", albumId)];

    public static (string Name, object? Value)[] GuestRow(Guid id, string name, Guid albumId) =>
        [("id", id), ("name", name), ("album_id", albumId)];

    public static (string Name, object? Value)[] ReviewRow(Guid id, string text, Guid albumId) =>
        [("id", id), ("text", text), ("album_id", albumId)];

    public static (string Name, object? Value)[] PlaylistRow(Guid id, string name) =>
        [("id", id), ("name", name)];

    public static (string Name, object? Value)[] BookmarkRow(
        Guid id,
        string note,
        Guid playlistId
    ) => [("id", id), ("note", note), ("playlist_id", playlistId)];

    public static (string Name, object? Value)[] PinboardRow(Guid id, string name) =>
        [("id", id), ("name", name)];

    public static (string Name, object? Value)[] PinRow(Guid id, string label, Guid pinboardId) =>
        [("id", id), ("label", label), ("pinboard_id", pinboardId)];

    /// <summary>The values of a further row of the same columns, for <c>ReturnsRows</c>.</summary>
    public static object?[] Values(params object?[] values) => values;

    private static void Register(MappingCatalog catalog)
    {
        catalog.Add<AlbumPersistence, Album, Guid, AlbumSnapshot>();
        catalog.Add<TrackPersistence, Track, Guid, TrackSnapshot>();
        catalog.Add<CreditPersistence, Credit, Guid, CreditSnapshot>();
        catalog.Add<ReviewPersistence, Review, Guid, ReviewSnapshot>();
        catalog.Add<GuestPersistence, Guest, Guid, GuestSnapshot>();
        catalog.Add<PlaylistPersistence, Playlist, Guid, PlaylistSnapshot>();
        catalog.Add<EntryPersistence, Entry, Guid, EntrySnapshot>();
        catalog.Add<BookmarkPersistence, Bookmark, Guid, BookmarkSnapshot>();
        catalog.Add<PinboardPersistence, Pinboard, Guid, PinboardSnapshot>();
        catalog.Add<PinPersistence, Pin, Guid, PinSnapshot>();
    }
}
