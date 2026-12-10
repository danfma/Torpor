using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Ordering.Domain.Customers;
using Ordering.Domain.Kernel;
using Ordering.Domain.Pricing;
using Ordering.Domain.Versioning;

namespace Ordering.Domain.Orders;

public sealed class Order : VersionedEntity, IIdentified<OrderId>
{
    private readonly OrderId _id;

    // Torpor swaps this list for a lazy one when the order is loaded (a readonly field is fine).
    [SuppressMessage(
        "Performance",
        "CA1859:Use concrete types when possible for improved performance",
        Justification = "A mapped collection field is declared IList<T> because Torpor swaps it for a lazy list; List<T> would not accept it."
    )]
    private readonly IList<OrderLine> _lines = new List<OrderLine>();

    private OrderStatus _status;
    private Money _total;
    private string? _notes;
    private DateTimeOffset? _placedAt;

    // Default: no customer. Torpor writes the key when it loads the order, and the loaded customer on request.
    private Reference<Customer, CustomerId> _customer;

    public Order(OrderId id, OrderNumber number, Money total)
    {
        _id = id;
        _total = total;
        Number = number;
    }

    // Used only by hydration, which writes every mapped field afterwards.
    private Order() { }

    public OrderId Id => _id;

    public OrderNumber Number { get; init; }

    public OrderStatus Status => _status;

    public Money Total => _total;

    public string? Notes => _notes;

    public DateTimeOffset? PlacedAt => _placedAt;

    /// <summary>
    /// Gets the customer reference: empty, key only (a loaded order) or loaded. Reading it never runs a
    /// query; load it with <c>InitializeAsync(order, OrderAssociations.Customer)</c>.
    /// </summary>
    public Reference<Customer, CustomerId> Customer => _customer;

    /// <summary>Gets the customer's id without loading the customer; null while no customer is set.</summary>
    public CustomerId? CustomerId => _customer.HasValue ? _customer.Key : null;

    /// <summary>
    /// Gets the lines, loaded on first enumeration. It returns the list itself, not a wrapper, so a
    /// session can load it without blocking a thread (<c>InitializeAsync(order.Lines)</c>).
    /// </summary>
    public IEnumerable<OrderLine> Lines => _lines;

    /// <summary>Adds a line, setting both sides: the collection and the line's own reference to the order.</summary>
    public void AddLine(OrderLine line)
    {
        _lines.Add(line);
        line.PlaceIn(this);
    }

    /// <summary>Removes a line; the mapping deletes its row (an orphan).</summary>
    public void RemoveLine(OrderLine line) => _lines.Remove(line);

    public void PlaceFor(Customer customer) => _customer = customer;

    /// <summary>Points at a customer by key alone, as a caller that has not loaded it does.</summary>
    public void PlaceFor(CustomerId customer) => _customer = customer;

    public void ClearCustomer() => _customer = default;

    public void Annotate(string notes) => _notes = notes;

    public void Reprice(Money total)
    {
        if (_status != OrderStatus.Draft)
        {
            throw new InvalidOperationException("Only draft orders can be repriced.");
        }

        _total = total;
    }

    public void Place(DateTimeOffset now)
    {
        if (_status != OrderStatus.Draft)
        {
            throw new InvalidOperationException("Only draft orders can be placed.");
        }

        _status = OrderStatus.Placed;
        _placedAt = now;
    }
}
