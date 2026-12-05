using System;

namespace Torpor.Samples.Tests.Tickets;

/// <summary>An entity whose mapping declares its key after another column.</summary>
public sealed class Ticket
{
    private readonly Guid _id;
    private readonly string _summary;

    public Ticket(Guid id, string summary)
    {
        _id = id;
        _summary = summary;
    }

    private Ticket() => _summary = "";

    public Guid Id => _id;

    public string Summary => _summary;
}
