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

    /// <summary>Unwraps the uuid.</summary>
    /// <param name="id">The identifier.</param>
    public static implicit operator Guid(JaTicketId id) => id.Value;
}

/// <summary>Links a target of each key type, and reads back its own version.</summary>
public sealed class JaBoard
{
    private readonly Guid _id;
    private readonly uint _version;
    private IList<JaDay> _days = [];
    private IList<JaNumber> _numbers = [];
    private IList<JaPrice> _prices = [];
    private IList<JaSeat> _seats = [];
    private IList<JaSlot> _slots = [];
    private IList<JaTicket> _tickets = [];
    private IList<JaWord> _words = [];

    private JaBoard() { }

    public Guid Id => _id;

    public uint Version => _version;

    public IList<JaDay> Days => _days;

    public IList<JaNumber> Numbers => _numbers;

    public IList<JaPrice> Prices => _prices;

    public IList<JaSeat> Seats => _seats;

    public IList<JaSlot> Slots => _slots;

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

public sealed class JaSlot
{
    private readonly short _id;

    private JaSlot() { }

    public short Id => _id;
}

public sealed class JaPrice
{
    private readonly decimal _id;

    private JaPrice() { }

    public decimal Id => _id;
}

public sealed class JaDay
{
    private readonly DateOnly _id;

    private JaDay() { }

    public DateOnly Id => _id;
}

/// <summary>A flag has two values, so it is a key only beside another column.</summary>
public readonly record struct JaSeatKey(bool Aisle, int Number);

public sealed class JaSeat
{
    private readonly JaSeatKey _id;

    private JaSeat() { }

    public JaSeatKey Id => _id;
}
