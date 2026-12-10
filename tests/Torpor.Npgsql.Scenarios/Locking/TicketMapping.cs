using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing.Locking;

namespace Torpor.Npgsql.Scenarios.Locking;

public sealed class TicketMapping : ClassMapping<Ticket>
{
    public TicketMapping()
    {
        Table("lock_tickets");
        Id<Guid>("<Id>k__BackingField");
        Property(ticket => ticket.Label);
        Version<int>("_version");
    }
}
