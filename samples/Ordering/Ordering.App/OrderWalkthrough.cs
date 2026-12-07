using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Sessions;

namespace Ordering.App;

/// <summary>
/// The life of one order through the public session API: create, reload, change, delete, roll back, and an
/// order that points to a customer, an order with lines, and an update another session already made stale. Each
/// step prints a line and checks what it observed, so a mismatch fails the run.
/// </summary>
/// <remarks>The steps use the async API; every call has a synchronous twin (Get, Flush, Commit...).</remarks>
public sealed class OrderWalkthrough(IServiceScopeFactory scopes)
{
    private const string Number = "2026-0001";
    private const string Notes = "Leave at the front desk";

    public async Task RunAsync()
    {
        var order = new Order(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From(Number),
            Money.From(99.90m, CurrencyCode.From("brl"))
        );

        await AddOrderAsync(order);
        await LoadTwiceAsync(order.Id);
        await AnnotateAsync(order.Id);
        await VerifyAnnotationAsync(order.Id);
        await DeleteOrderAsync(order.Id);
        await RefuseAStaleUpdateAsync();
        await RollBackAnotherOrderAsync();
        await OrderForACustomerAsync();
        await OrderWithLinesAsync();
    }

    // Add only tracks the order; committing the transaction flushes it as an INSERT.
    private async Task AddOrderAsync(Order order)
    {
        await using var sessionScope = scopes.CreateAsyncScope();
        var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();
        await using var transaction = await session.BeginTransactionAsync();

        session.Add(order);

        await transaction.CommitAsync();

        Report($"Added order {order.Number.Value} ({order.Id.Value}) and committed");
    }

    // The second Get is answered by the session's identity map: same instance, no query.
    private async Task LoadTwiceAsync(OrderId id)
    {
        await using var sessionScope = scopes.CreateAsyncScope();
        var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();

        var first = Expect.Found(await session.GetAsync<Order, OrderId>(id), "Order not found.");
        var second = await session.GetAsync<Order, OrderId>(id);

        Expect.That(first.Number.Value == Number, "The order number was not hydrated.");
        Expect.That(first.Total.Amount == 99.90m, "The order total was not hydrated.");
        Expect.That(first.Total.Currency.Value == "BRL", "The order currency was not hydrated.");
        Expect.That(first.Status == OrderStatus.Draft, "A new order should be a draft.");
        Expect.That(ReferenceEquals(first, second), "The second Get returned another instance.");

        Report("Loaded it in a new session; the second Get returned the same instance");
    }

    // The flush UPDATEs only the changed column; the integration tests assert the SQL itself.
    private async Task AnnotateAsync(OrderId id)
    {
        await using var sessionScope = scopes.CreateAsyncScope();
        var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();

        var order = Expect.Found(await session.GetAsync<Order, OrderId>(id), "Order not found.");

        order.Annotate(Notes);

        await session.FlushAsync();

        Report("Annotated it and flushed");
    }

    private async Task VerifyAnnotationAsync(OrderId id)
    {
        await using var sessionScope = scopes.CreateAsyncScope();
        var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();

        var order = Expect.Found(await session.GetAsync<Order, OrderId>(id), "Order not found.");

        Expect.That(order.Notes == Notes, $"Expected notes '{Notes}' but found '{order.Notes}'.");
        Expect.That(order.Number.Value == Number, "The update changed the order number.");

        Report("Reloaded it in a new session: the notes persisted");
    }

    // Delete only marks the order: Get answers null at once, and the flush sends the DELETE.
    private async Task DeleteOrderAsync(OrderId id)
    {
        await using (var sessionScope = scopes.CreateAsyncScope())
        {
            var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();
            var order = Expect.Found(
                await session.GetAsync<Order, OrderId>(id),
                "Order not found."
            );

            session.Delete(order);

            Expect.That(
                await session.GetAsync<Order, OrderId>(id) is null,
                "A deleted order was still returned by Get."
            );

            await session.FlushAsync();
        }

        Report("Deleted it and flushed");

        await using var checkScope = scopes.CreateAsyncScope();
        var check = checkScope.ServiceProvider.GetRequiredService<ISession>();

        Expect.That(
            await check.GetAsync<Order, OrderId>(id) is null,
            "The deleted order is still in the database."
        );

        Report("Looked it up in a new session: it is gone");
    }

    // Orders are versioned: two sessions load the same order, the first one's update wins, and the second
    // one's is refused instead of overwriting it (optimistic concurrency, ADR-0010).
    private async Task RefuseAStaleUpdateAsync()
    {
        var contested = new Order(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From("2026-0004"),
            Money.From(30m, CurrencyCode.From("BRL"))
        );

        await using (var seed = sessions.OpenSession())
        {
            seed.Add(contested);

            await seed.FlushAsync();
        }

        await using var first = sessions.OpenSession();
        await using var second = sessions.OpenSession();

        var winner = Expect.Found(
            await first.GetAsync<Order, OrderId>(contested.Id),
            "Order not found."
        );

        var loser = Expect.Found(
            await second.GetAsync<Order, OrderId>(contested.Id),
            "Order not found."
        );

        winner.Annotate("Updated first");
        await first.FlushAsync();

        Expect.That(
            winner.Version == 1,
            $"The first update should have made version 1, not {winner.Version}."
        );

        Report("Two sessions loaded an order; the first updated it and its version became 1");

        loser.Annotate("Updated second");

        try
        {
            await second.FlushAsync();

            throw new ExpectationFailedException("The stale update was not refused.");
        }
        catch (StaleObjectStateException stale)
        {
            Expect.That(stale.Identifier.Equals(contested.Id), "The refusal names another order.");
        }

        await using var check = sessions.OpenSession();

        var stored = Expect.Found(
            await check.GetAsync<Order, OrderId>(contested.Id),
            "Order not found."
        );

        Expect.That(stored.Notes == "Updated first", "The refused update overwrote the first one.");
        Expect.That(stored.Version == 1, "The refused update changed the stored version.");

        Report(
            "The second session's update was refused (StaleObjectStateException); the first one's stands"
        );
    }

    // The order is flushed inside the transaction, so it reaches the database before the rollback
    // takes it away again.
    private async Task RollBackAnotherOrderAsync()
    {
        var discarded = new Order(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From("2026-0002"),
            Money.From(10m, CurrencyCode.From("BRL"))
        );

        await using (var sessionScope = scopes.CreateAsyncScope())
        {
            var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();
            await using var transaction = await session.BeginTransactionAsync();

            session.Add(discarded);

            await session.FlushAsync();
            await transaction.RollbackAsync();
        }

        Report("Added another order, flushed it and rolled the transaction back");

        // A rollback discards its session (every member except dispose throws), so verify in a new one.
        await using var checkScope = scopes.CreateAsyncScope();
        var check = checkScope.ServiceProvider.GetRequiredService<ISession>();

        var found = await check.GetAsync<Order, OrderId>(discarded.Id);

        Expect.That(found is null, "The rolled back order is still in the database.");

        Report("Looked it up in a new session: it is absent");
    }

    // An order points to its customer through a lazy reference: the foreign key is readable at once, the
    // customer loads on first access, and a flush writes a new customer before the order that needs it.
    private async Task OrderForACustomerAsync()
    {
        var ana = new Customer(CustomerId.From(Guid.NewGuid()), "Ana");
        var bia = new Customer(CustomerId.From(Guid.NewGuid()), "Bia");

        var order = new Order(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From("2026-0003"),
            Money.From(25m, CurrencyCode.From("BRL"))
        );

        order.PlaceFor(ana);

        await using (var sessionScope = scopes.CreateAsyncScope())
        {
            var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();
            // The order is added before its customers; the flush still inserts the customers first.
            session.Add(order);
            session.Add(ana);
            session.Add(bia);

            await session.FlushAsync();
        }

        Report("Created two customers and an order for the first, in one flush");

        await LoadCustomerAsync(order.Id, ana.Id);
        await RePointAsync(order.Id, bia.Id);
        await DeleteOrderAndCustomersAsync(order.Id, ana.Id, bia.Id);
    }

    private async Task LoadCustomerAsync(OrderId orderId, CustomerId customerId)
    {
        await using var sessionScope = scopes.CreateAsyncScope();
        var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();

        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(orderId),
            "Order not found."
        );

        Expect.That(order.CustomerId == customerId, "The order did not keep its customer id.");

        // Loads the customer without blocking a thread: the next order.Customer is an identity-map hit.
        var loaded = await session.GetAsync<Customer, CustomerId>(order.CustomerId!.Value);

        Expect.That(
            ReferenceEquals(order.Customer, loaded),
            "The lazy reference loaded another instance."
        );
        Expect.That(order.Customer?.Name == "Ana", "The customer was not hydrated.");

        Report(
            "Reloaded the order: its customer id read without a query and the customer loaded lazily"
        );
    }

    // Only the foreign key column is written; the customers are untouched.
    private async Task RePointAsync(OrderId orderId, CustomerId customerId)
    {
        await using (var sessionScope = scopes.CreateAsyncScope())
        {
            var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();
            var order = Expect.Found(
                await session.GetAsync<Order, OrderId>(orderId),
                "Order not found."
            );

            var customer = Expect.Found(
                await session.GetAsync<Customer, CustomerId>(customerId),
                "Customer not found."
            );

            order.PlaceFor(customer);

            await session.FlushAsync();
        }

        await using var checkScope = scopes.CreateAsyncScope();
        var check = checkScope.ServiceProvider.GetRequiredService<ISession>();

        var reloaded = Expect.Found(
            await check.GetAsync<Order, OrderId>(orderId),
            "Order not found."
        );

        Expect.That(reloaded.CustomerId == customerId, "The re-pointed customer was not stored.");

        Report("Re-pointed the order to the second customer and flushed");
    }

    // The flush deletes the order before the customers it points to, whatever order they were marked in.
    private async Task DeleteOrderAndCustomersAsync(OrderId orderId, params CustomerId[] customers)
    {
        await using (var sessionScope = scopes.CreateAsyncScope())
        {
            var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();
            foreach (var customerId in customers)
            {
                session.Delete(
                    Expect.Found(
                        await session.GetAsync<Customer, CustomerId>(customerId),
                        "Customer not found."
                    )
                );
            }

            session.Delete(
                Expect.Found(await session.GetAsync<Order, OrderId>(orderId), "Order not found.")
            );

            await session.FlushAsync();
        }

        Report("Deleted the order and both customers in one flush");
    }

    // The order owns its lines: they are inserted with it (after it, by the foreign key), a line
    // removed from the collection is deleted, and deleting the order deletes the lines first.
    private async Task OrderWithLinesAsync()
    {
        var order = new Order(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From("2026-0004"),
            Money.From(40m, CurrencyCode.From("BRL"))
        );

        var keep = new OrderLine(Guid.NewGuid(), "Desk lamp", 1);
        var drop = new OrderLine(Guid.NewGuid(), "Spare bulb", 3);

        order.AddLine(keep);
        order.AddLine(drop);

        await using (var sessionScope = scopes.CreateAsyncScope())
        {
            var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();
            session.Add(order);

            await session.FlushAsync();
        }

        Report("Created an order with two lines in one flush: the order first, then its lines");

        await LoadLinesAsync(order.Id, expected: 2);
        await RemoveLineAsync(order.Id, drop.Id);
        await LoadLinesAsync(order.Id, expected: 1);
        await DeleteOrderWithLinesAsync(order.Id, keep.Id);
    }

    // The lines load lazily on the first read; InitializeAsync loads them without blocking a thread.
    private async Task LoadLinesAsync(OrderId orderId, int expected)
    {
        await using var sessionScope = scopes.CreateAsyncScope();
        var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();

        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(orderId),
            "Order not found."
        );

        Expect.That(!LazyCollections.IsInitialized(order.Lines), "The lines were loaded eagerly.");

        await session.InitializeAsync(order.Lines);

        var lines = order.Lines.ToList();

        Expect.That(lines.Count == expected, $"Expected {expected} lines but found {lines.Count}.");

        Expect.That(
            lines.All(line => line.OrderId == orderId),
            "A line does not point back at its order."
        );

        Report($"Reloaded the order: its {expected} line(s) loaded on demand");
    }

    // The mapping deletes orphans, so taking a line out of the collection deletes its row.
    private async Task RemoveLineAsync(OrderId orderId, Guid lineId)
    {
        await using var sessionScope = scopes.CreateAsyncScope();
        var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();

        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(orderId),
            "Order not found."
        );

        await session.InitializeAsync(order.Lines);

        order.RemoveLine(order.Lines.Single(line => line.Id == lineId));

        await session.FlushAsync();

        await using var checkScope = scopes.CreateAsyncScope();
        var check = checkScope.ServiceProvider.GetRequiredService<ISession>();

        Expect.That(
            await check.GetAsync<OrderLine, Guid>(lineId) is null,
            "The removed line is still in the database."
        );

        Report("Removed a line from the order and flushed: its row is gone");
    }

    // Nothing is loaded for the delete: the flush loads the lines it must delete, then deletes them
    // before the order, or the foreign key would refuse.
    private async Task DeleteOrderWithLinesAsync(OrderId orderId, Guid lineId)
    {
        await using (var sessionScope = scopes.CreateAsyncScope())
        {
            var session = sessionScope.ServiceProvider.GetRequiredService<ISession>();
            session.Delete(
                Expect.Found(await session.GetAsync<Order, OrderId>(orderId), "Order not found.")
            );

            await session.FlushAsync();
        }

        await using var checkScope = scopes.CreateAsyncScope();
        var check = checkScope.ServiceProvider.GetRequiredService<ISession>();

        Expect.That(
            await check.GetAsync<Order, OrderId>(orderId) is null,
            "The deleted order is still in the database."
        );

        Expect.That(
            await check.GetAsync<OrderLine, Guid>(lineId) is null,
            "The line of the deleted order is still in the database."
        );

        Report("Deleted the order: its remaining line was deleted with it");
    }

    private static void Report(string step) => Console.WriteLine($"  ok  {step}");
}
