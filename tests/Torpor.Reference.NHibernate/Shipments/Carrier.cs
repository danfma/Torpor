using System;

namespace Torpor.NHibernateReference.Shipments;

/// <summary>
/// The target of the many-to-one of <see cref="Shipment"/>. It is not sealed and exposes virtual
/// members, because NHibernate's lazy many-to-one is a proxy subclass of it (ADR-0008, which
/// Torpor replaces with a struct field).
/// </summary>
public class Carrier
{
    private readonly Guid _id;
    private readonly string _name;

    private Carrier(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    // NHibernate creates hydrated instances and proxies through this constructor.
    protected Carrier()
        : this(Guid.Empty, string.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public virtual Guid Id => _id;

    /// <summary>Gets the name; reading it initializes a proxy.</summary>
    public virtual string Name => _name;

    /// <summary>Creates a carrier that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="name">The name.</param>
    /// <returns>The new carrier.</returns>
    public static Carrier Named(Guid id, string name) => new(id, name);
}
