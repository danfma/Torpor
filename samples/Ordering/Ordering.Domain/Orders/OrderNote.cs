using System;

namespace Ordering.Domain.Orders;

/// <summary>A tenant-owned note; the original orders and customers remain explicitly global.</summary>
public sealed class OrderNote
{
    private OrderNote() { }

    public OrderNote(Guid id, string text)
    {
        Id = id;
        Text = text;
    }

    public Guid Id { get; private set; }
    public Guid Tenant { get; private set; }
    public string Text { get; private set; } = "";
}
