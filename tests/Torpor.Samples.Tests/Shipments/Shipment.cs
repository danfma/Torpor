using System;

namespace Torpor.Samples.Tests.Shipments;

/// <summary>An entity with a component whose members may be NULL.</summary>
public sealed class Shipment
{
    private readonly Guid _id;
    private readonly Address _destination;

    public Shipment(Guid id, Address destination)
    {
        _id = id;
        _destination = destination;
    }

    private Shipment() { }

    public Guid Id => _id;

    public Address Destination => _destination;
}
