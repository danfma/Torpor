using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Sessions;

namespace Ordering.App;

/// <summary>
/// The life of one order through the public session API: create, reload, change, delete, roll back. Each
/// step prints a line and checks what it observed, so a mismatch fails the run.
/// </summary>
/// <remarks>The steps use the async API; every call has a synchronous twin (Get, Flush, Commit...).</remarks>
public sealed class OrderWalkthrough(SessionFactory sessions)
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
        await RollBackAnotherOrderAsync();
    }

    // Add only tracks the order; committing the transaction flushes it as an INSERT.
    private async Task AddOrderAsync(Order order)
    {
        await using var session = sessions.OpenSession();
        await using var transaction = await session.BeginTransactionAsync();

        session.Add(order);

        await transaction.CommitAsync();

        Report($"Added order {order.Number.Value} ({order.Id.Value}) and committed");
    }

    // The second Get is answered by the session's identity map: same instance, no query.
    private async Task LoadTwiceAsync(OrderId id)
    {
        await using var session = sessions.OpenSession();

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
        await using var session = sessions.OpenSession();

        var order = Expect.Found(await session.GetAsync<Order, OrderId>(id), "Order not found.");

        order.Annotate(Notes);

        await session.FlushAsync();

        Report("Annotated it and flushed");
    }

    private async Task VerifyAnnotationAsync(OrderId id)
    {
        await using var session = sessions.OpenSession();

        var order = Expect.Found(await session.GetAsync<Order, OrderId>(id), "Order not found.");

        Expect.That(order.Notes == Notes, $"Expected notes '{Notes}' but found '{order.Notes}'.");
        Expect.That(order.Number.Value == Number, "The update changed the order number.");

        Report("Reloaded it in a new session: the notes persisted");
    }

    // Delete only marks the order: Get answers null at once, and the flush sends the DELETE.
    private async Task DeleteOrderAsync(OrderId id)
    {
        await using (var session = sessions.OpenSession())
        {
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

        await using var check = sessions.OpenSession();

        Expect.That(
            await check.GetAsync<Order, OrderId>(id) is null,
            "The deleted order is still in the database."
        );

        Report("Looked it up in a new session: it is gone");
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

        await using (var session = sessions.OpenSession())
        await using (var transaction = await session.BeginTransactionAsync())
        {
            session.Add(discarded);

            await session.FlushAsync();
            await transaction.RollbackAsync();
        }

        Report("Added another order, flushed it and rolled the transaction back");

        // A rollback discards its session (every member except dispose throws), so verify in a new one.
        await using var check = sessions.OpenSession();

        var found = await check.GetAsync<Order, OrderId>(discarded.Id);

        Expect.That(found is null, "The rolled back order is still in the database.");

        Report("Looked it up in a new session: it is absent");
    }

    private static void Report(string step) => Console.WriteLine($"  ok  {step}");
}
