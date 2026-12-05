using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Tickets;

/// <summary>The key is the second column, so its shape ordinal is 1.</summary>
public sealed class TicketMapping : ClassMapping<Ticket>
{
    public TicketMapping()
    {
        Table("tickets");
        Field<string>("_summary");
        Id<Guid>("_id");
    }
}
