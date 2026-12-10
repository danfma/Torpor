using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Albums;

/// <summary>A member of <see cref="Album"/> with a collection of its own, for a cascade through two levels.</summary>
public sealed class Track : IIdentified<Guid>
{
    private readonly Guid _id;
    private string _title;
    private Reference<Album, Guid> _album;
    private IList<Credit> _credits = new List<Credit>();

    public Track(Guid id, string title)
    {
        _id = id;
        _title = title;
    }

    private Track() => _title = "";

    public Guid Id => _id;

    public string Title => _title;

    public Guid AlbumId => _album.HasValue ? _album.Key : default;

    /// <summary>Gets the reference to the album: empty, key only, or loaded.</summary>
    public Reference<Album, Guid> Album => _album;

    public IEnumerable<Credit> Credits => _credits;

    public void PlaceOn(Album album) => _album = album;

    /// <summary>Points at an album by key alone, as a caller that has not loaded it does.</summary>
    public void PlaceOnKey(Guid albumId) => _album = albumId;

    public void Retitle(string title) => _title = title;

    public void AddCredit(Credit credit)
    {
        _credits.Add(credit);
        credit.PlaceOn(this);
    }
}
