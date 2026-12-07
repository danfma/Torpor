using System;
using System.Collections.Generic;

namespace Torpor.NHibernateReference.Versions;

/// <summary>A versioned owner with an inverse bag of <see cref="Entry"/>, the optimistic locking under observation.</summary>
public sealed class Ledger
{
    private readonly Guid _id;
    // NHibernate writes the version by reflection.
#pragma warning disable CS0649
    private readonly int _version;
#pragma warning restore CS0649
    private string _name = string.Empty;
    private readonly IList<Entry> _entries = new List<Entry>();

    private Ledger(Guid id) => _id = id;

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Ledger()
        : this(Guid.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the version NHibernate keeps.</summary>
    public int Version => _version;

    /// <summary>Gets or sets the name.</summary>
    public string Name
    {
        get => _name;
        set => _name = value;
    }

    /// <summary>Gets the entries.</summary>
    public IList<Entry> Entries => _entries;

    /// <summary>Creates a ledger that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="name">The name.</param>
    /// <returns>The new ledger.</returns>
    public static Ledger Create(Guid id, string name) => new(id) { _name = name };
}

/// <summary>A child of <see cref="Ledger"/>, with no version of its own.</summary>
public sealed class Entry
{
    private readonly Guid _id;
    private Ledger? _ledger;

    private Entry(Guid id) => _id = id;

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Entry()
        : this(Guid.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the owner.</summary>
    public Ledger? Ledger => _ledger;

    /// <summary>Creates an entry that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="ledger">The owner.</param>
    /// <returns>The new entry.</returns>
    public static Entry Create(Guid id, Ledger ledger) => new(id) { _ledger = ledger };
}
