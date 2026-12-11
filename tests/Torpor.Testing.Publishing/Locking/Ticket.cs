using System;

namespace Torpor.Testing.Publishing.Locking;

/// <summary>
/// A row versioned by a counter, for the explicit increment scenarios (ADR-0020, Amendment 4): two
/// rows can hold the same version, and its identifier can be altered in memory.
/// </summary>
public sealed class Ticket
{
    private int _version;

    private Ticket() { }

    public Ticket(Guid id, string label)
    {
        Id = id;
        Label = label;
    }

    public Guid Id { get; private set; }

    public string Label { get; private set; } = "";

    public int Version => _version;

    public void Relabel(string label) => Label = label;

    /// <summary>Alters the identifier after the instance was tracked, which the session refuses to write.</summary>
    public void ChangeIdTo(Guid id) => Id = id;
}
