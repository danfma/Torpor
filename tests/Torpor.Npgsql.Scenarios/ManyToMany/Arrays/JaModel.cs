using System;
using System.Collections.Generic;

namespace Torpor.Npgsql.Scenarios.ManyToMany.Arrays;

/// <summary>A ticket's identifier, stored as the uuid it wraps.</summary>
public readonly record struct JaTicketId
{
    private JaTicketId(Guid value) => Value = value;

    /// <summary>Gets the stored uuid.</summary>
    public Guid Value { get; }

    /// <summary>Wraps a uuid.</summary>
    /// <param name="value">The uuid, not empty.</param>
    /// <returns>The identifier.</returns>
    /// <exception cref="ArgumentException">The uuid is empty.</exception>
    public static JaTicketId From(Guid value) =>
        value == Guid.Empty
            ? throw new ArgumentException("A ticket needs a uuid.", nameof(value))
            : new JaTicketId(value);

    /// <summary>Wraps a uuid.</summary>
    /// <param name="value">The uuid, not empty.</param>
    public static implicit operator JaTicketId(Guid value) => From(value);
}

/// <summary>Links a target of each key type, and reads back its own version.</summary>
public sealed class JaBoard
{
    private readonly Guid _id;
    private readonly uint _version;
    private IList<JaNumber> _numbers = [];
    private IList<JaTicket> _tickets = [];
    private IList<JaWord> _words = [];

    private JaBoard() { }

    public Guid Id => _id;

    public uint Version => _version;

    public IList<JaNumber> Numbers => _numbers;

    public IList<JaTicket> Tickets => _tickets;

    public IList<JaWord> Words => _words;
}

public sealed class JaNumber
{
    private readonly long _id;

    private JaNumber() { }

    public long Id => _id;
}

public sealed class JaTicket
{
    private readonly JaTicketId _id;

    private JaTicket() { }

    public JaTicketId Id => _id;
}

public sealed class JaWord
{
    private readonly string _id = "";

    private JaWord() { }

    public string Id => _id;
}
