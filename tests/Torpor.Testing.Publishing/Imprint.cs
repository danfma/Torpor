using System;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing;

public sealed class Imprint : IIdentified<Guid>
{
    private readonly Guid _id;
    private string _name;
    private Reference<Publisher, Guid> _publisher;

    public Imprint(Guid id, string name, Publisher publisher)
    {
        _id = id;
        _name = name;
        _publisher = publisher;
    }

    private Imprint() => _name = "";

    public Guid Id => _id;

    public string Name => _name;

    public Publisher Publisher => _publisher.Target;

    public Guid PublisherId => _publisher.HasValue ? _publisher.Key : default;

    /// <summary>Points at a publisher by key only, as a caller that has not loaded it does.</summary>
    public void PointAt(Guid publisherId) => _publisher = publisherId;

    /// <summary>Empties the reference, which a NOT NULL mapping must refuse to write.</summary>
    public void LeaveUnassigned() => _publisher = default;
}
