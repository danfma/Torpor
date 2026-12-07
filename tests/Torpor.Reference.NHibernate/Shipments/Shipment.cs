using System;

namespace Torpor.NHibernateReference.Shipments;

/// <summary>A shipment sent by a <see cref="Carrier"/>, the many-to-one under observation.</summary>
public sealed class Shipment
{
    private readonly Guid _id;
    private readonly Carrier? _carrier;

    private Shipment(Guid id, Carrier carrier)
    {
        _id = id;
        _carrier = carrier;
    }

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Shipment()
        : this(Guid.Empty, null!) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the carrier: a proxy until something other than its identifier is read.</summary>
    public Carrier? Carrier => _carrier;

    /// <summary>Creates a shipment that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="carrier">The carrier.</param>
    /// <returns>The new shipment.</returns>
    public static Shipment SentBy(Guid id, Carrier carrier) => new(id, carrier);
}
