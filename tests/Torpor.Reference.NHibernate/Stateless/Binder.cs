using System;
using System.Collections.Generic;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>An owner whose collection owns the key column of its <see cref="Leaf"/> children (a unidirectional one-to-many).</summary>
public sealed class Binder
{
    private readonly Guid _id;
    private readonly IList<Leaf> _leaves = new List<Leaf>();

    private Binder(Guid id) => _id = id;

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Binder()
        : this(Guid.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the leaves.</summary>
    public IList<Leaf> Leaves => _leaves;

    /// <summary>Creates a binder that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns>The new binder.</returns>
    public static Binder Create(Guid id) => new(id);
}

/// <summary>A child that maps no reference to its <see cref="Binder"/>: the binder's collection writes the key.</summary>
public sealed class Leaf
{
    private readonly Guid _id;

    private Leaf(Guid id) => _id = id;

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Leaf()
        : this(Guid.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Creates a leaf that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns>The new leaf.</returns>
    public static Leaf Create(Guid id) => new(id);
}
