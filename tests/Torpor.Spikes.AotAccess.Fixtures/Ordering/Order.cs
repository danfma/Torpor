using System;
using System.Collections.Generic;

namespace Torpor.Spikes.Ordering;

public sealed class Order
{
    private readonly OrderId _id;
    private readonly IList<OrderLine> _lines = new List<OrderLine>();

    // Trap on purpose: a readonly lazy field makes C# read it through a defensive copy.
    private readonly LazyRuntime.LazyRef<Customer, CustomerId> _approver;
    private OrderStatus _status;
    private Money _total;
    private InternalLazyRef<Customer> _customer;
    private InternalAudit? _audit;
    private LazyLoading.LazyRef<Customer, CustomerId> _billingContact;
    private LazyRuntime.LazyRef<Customer, CustomerId> _shippingContact;

    public Order(OrderId id, string number)
    {
        _id = id;
        _total = Money.From(0m, "BRL");
        Number = number;
    }

    // Used only by hydration. It leaves value-object fields at default(T), which the domain treats
    // as invalid: hydration must write every mapped field before the entity becomes visible.
    private Order()
    {
        Number = string.Empty;
    }

    public OrderId Id => _id;

    public string Number { get; init; }

    public OrderStatus Status => _status;

    public Money Total => _total;

    public IEnumerable<OrderLine> Lines => _lines;

    public Customer? Customer => _customer.Value;

    public bool IsAudited => _audit is not null;

    public Customer? BillingContact => _billingContact.Value;

    public CustomerId BillingContactId => _billingContact.Id;

    public Customer? ShippingContact => _shippingContact.Value;

    public Customer? Approver => _approver.Value;

    public void Place()
    {
        if (_status != OrderStatus.Draft)
        {
            throw new InvalidOperationException("Only draft orders can be placed.");
        }

        _status = OrderStatus.Placed;
    }
}
