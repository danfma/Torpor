using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Albums;

/// <summary>
/// The owner of three collections with three cascades (ADR-0009): tracks (all and delete orphans,
/// with credits of their own), reviews (all) and guests (none).
/// </summary>
public sealed class Album : IIdentified<Guid>
{
    private Guid _id;
    private IList<Review> _reviews = new List<Review>();
    private string _title;
    private IList<Track> _tracks = new List<Track>();
    private IList<Guest> _guests = new List<Guest>();

    public Album(Guid id, string title)
    {
        _id = id;
        _title = title;
    }

    private Album() => _title = "";

    public Guid Id => _id;

    public string Title => _title;

    /// <summary>The collection itself, as a domain that wants <c>InitializeAsync</c> to work exposes it.</summary>
    public IEnumerable<Track> Tracks => _tracks;

    public IEnumerable<Review> Reviews => _reviews;

    public IEnumerable<Guest> Guests => _guests;

    /// <summary>The list that the field holds, to hand to another album and share it.</summary>
    public IList<Track> TrackList => _tracks;

    public void Retitle(string title) => _title = title;

    /// <summary>Alters the identifier after the instance was tracked, which the session refuses to write.</summary>
    public void ChangeIdTo(Guid id) => _id = id;

    /// <summary>Sets both sides, as the domain must: the collection and the track's own reference.</summary>
    public void AddTrack(Track track)
    {
        _tracks.Add(track);
        track.PlaceOn(this);
    }

    /// <summary>Adds to the collection only, which leaves the track's reference as it was.</summary>
    public void AddTrackToTheCollectionOnly(Track track) => _tracks.Add(track);

    public void RemoveTrack(Track track) => _tracks.Remove(track);

    public void ClearTracks() => _tracks.Clear();

    public void ReplaceTracks(IList<Track> tracks) => _tracks = tracks;

    public void ShareTracksWith(Album other) => other._tracks = _tracks;

    public void AddReview(Review review)
    {
        _reviews.Add(review);
        review.PlaceOn(this);
    }

    public void RemoveReview(Review review) => _reviews.Remove(review);

    public void ReplaceReviews(IList<Review> reviews) => _reviews = reviews;

    public void AddGuest(Guest guest)
    {
        _guests.Add(guest);
        guest.PlaceOn(this);
    }

    /// <summary>Adds to the collection only, which leaves the guest's reference as it was.</summary>
    public void AddGuestToTheCollectionOnly(Guest guest) => _guests.Add(guest);
}
