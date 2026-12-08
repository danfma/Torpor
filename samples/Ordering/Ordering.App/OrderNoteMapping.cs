using System;
using Ordering.Domain.Orders;
using Torpor.Mapping;

namespace Ordering.App;

// Kept in the hosted app so the reusable global Ordering registry and benchmark fixtures do not
// silently become tenant-enabled. This composition root opts into this additional mapping explicitly.
internal sealed class OrderNoteMapping : ClassMapping<OrderNote>
{
    public OrderNoteMapping()
    {
        Table("order_notes");
        Id<Guid>("<Id>k__BackingField");
        TenantId(note => note.Tenant);
        Property(note => note.Text);
    }
}
