using System;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence;

namespace Ordering.App;

/// <summary>
/// The typed path over the same session (ADR-0023): the generated <see cref="OrderingSession"/>,
/// its repositories and the queries of their partial methods, from signatures and from <c>[Query]</c>.
/// </summary>
public sealed class QueryThroughTheContext(OrderingSession ordering) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var currency = CurrencyCode.From("BRL");
        var number = OrderNumber.From($"CTX-{Guid.NewGuid():N}");
        var customer = new Customer(CustomerId.From(Guid.NewGuid()), "Context customer");
        var order = new Order(OrderId.From(Guid.NewGuid()), number, Money.From(25m, currency));

        order.PlaceFor(customer);
        ordering.Customers.Add(customer);
        ordering.Orders.Add(order);
        await ordering.FlushAsync(cancellationToken);

        var ofCustomer = await ordering.Orders.OfCustomer(
            OrderStatus.Draft,
            customer.Id,
            cancellationToken
        );

        var found = await ordering.Orders.FindByNumber(number, cancellationToken);
        var same = await ordering.Orders.GetByNumber(number, cancellationToken);
        var drafts = await ordering.Orders.WithStatus(OrderStatus.Draft, cancellationToken);
        var count = await ordering.Orders.CountAll(cancellationToken);

        var draftsAmong = await ordering.Orders.InStatus(
            [order.Id],
            OrderStatus.Draft,
            cancellationToken
        );

        var largest = await ordering.Orders.LargestOfCustomer(
            customer.Id,
            minimum: 10m,
            OrderAssociations.Lines,
            cancellationToken
        );

        var missing = await ordering.Orders.FindByNumber(
            OrderNumber.From($"CTX-{Guid.NewGuid():N}"),
            cancellationToken
        );

        Expect.That(
            ofCustomer.Count == 1 && ReferenceEquals(ofCustomer[0], order),
            "The orders of the customer are not the order added through the context."
        );

        Expect.That(
            ReferenceEquals(found, order) && ReferenceEquals(same, order),
            "A query by number did not return the tracked order."
        );

        Expect.That(
            draftsAmong.Count == 1
                && largest.Count == 1
                && ReferenceEquals(draftsAmong[0], order)
                && ReferenceEquals(largest[0], order),
            "A query written as text did not return the tracked order."
        );

        Expect.That(missing is null, "A query by an unknown number returned an order.");

        Expect.That(
            drafts.Contains(order) && count >= drafts.Count,
            "The draft orders or the count of every order is incorrect."
        );

        Expect.That(
            await ordering.Orders.AnyIn(currency, cancellationToken),
            "No order is priced in the currency of the order just added."
        );

        Expect.That(
            ReferenceEquals(
                await ordering.Customers.GetAsync(customer.Id, cancellationToken),
                customer
            ),
            "The customer repository lost the identity of the customer."
        );

        ordering.Orders.Delete(order);
        ordering.Customers.Delete(customer);
        await ordering.FlushAsync(cancellationToken);

        Report.Write(
            "Queried orders through the generated context: typed repositories, queries from method signatures and from query text, one identity map"
        );
    }
}
