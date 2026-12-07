using System;
using Torpor.Testing.Publishing.LazyLoading;

namespace Torpor.Testing.Publishing;

public sealed class Imprint
{
    private readonly Guid _id;
    private string _name;
    private LazyRef<Publisher, Guid> _publisher;

    public Imprint(Guid id, string name, Publisher publisher)
    {
        _id = id;
        _name = name;
        _publisher.Set(publisher, publisher.Id);
    }

    private Imprint() => _name = "";

    public Guid Id => _id;

    public string Name => _name;

    public Publisher Publisher => _publisher.Value!;

    public Guid PublisherId => _publisher.Id;

    /// <summary>Points at a publisher by key only, as a caller that has not loaded it does.</summary>
    public void PointAt(Guid publisherId) => _publisher.SetId(publisherId);

    /// <summary>Points at a publisher instance under a key that is not its own, as a caller that mixes two up does.</summary>
    public void PointAtWithKey(Publisher publisher, Guid publisherId) =>
        _publisher.Set(publisher, publisherId);

    /// <summary>Empties the reference, which a NOT NULL mapping must refuse to write.</summary>
    public void LeaveUnassigned() => _publisher.Clear();
}
