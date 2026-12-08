using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Sessions;
using Torpor.Sessions;

namespace Ordering.ContextSpike;

/// <summary>Every kind of repository method of the spike, run against PostgreSQL.</summary>
internal static class ContextWalkthrough
{
    public static async Task RunAsync(SessionFactory factory)
    {
        // A run marker keeps the rows of this run apart from earlier runs on the same database.
        var run = Guid.NewGuid().ToString("N")[..8];
        var customerName = $"spike-{run}";
        var customerId = CustomerId.From(Guid.NewGuid());
        var large = OrderId.From(Guid.NewGuid());
        var small = OrderId.From(Guid.NewGuid());
        var draft = OrderId.From(Guid.NewGuid());

        await using (var session = factory.OpenSession())
        {
            var db = new OrderingSession(session);
            var customer = new Customer(customerId, customerName);
            db.Customers.Add(customer);
            db.Customers.Add(new Customer(CustomerId.From(Guid.NewGuid()), $"Ana-{run}"));

            var placedLarge = NewOrder(large, $"{run}-1", 5000m);
            placedLarge.PlaceFor(customer);
            placedLarge.Place(DateTimeOffset.UtcNow);
            db.Orders.Add(placedLarge);

            var placedSmall = NewOrder(small, $"{run}-2", 10m);
            placedSmall.PlaceFor(customer);
            placedSmall.Place(DateTimeOffset.UtcNow.AddMinutes(-5));
            db.Orders.Add(placedSmall);

            var pending = NewOrder(draft, $"{run}-3", 7000m);
            pending.PlaceFor(customer);
            db.Orders.Add(pending);

            await db.FlushAsync();
            Console.WriteLine($"added 1 customer and 3 orders (run {run})");
        }

        await using (var session = factory.OpenSession())
        {
            var db = new OrderingSession(session);

            // Typed Get: db.Orders.GetAsync(customerId) does not compile (CS1503).
            var loaded = await db.Orders.GetAsync(large);
            Expect(
                loaded?.Number == OrderNumber.From($"{run}-1"),
                "GetAsync(OrderId) loads the order"
            );

            var byNumber = await db.Orders.FindByNumber(OrderNumber.From($"{run}-2"));
            Expect(byNumber?.Id == small, "signature query FindByNumber returns the single match");

            var placed = await db.Orders.FindByStatus(OrderStatus.Placed);
            Expect(
                placed.Any(order => order.Id == large)
                    && placed.All(order => order.Status == OrderStatus.Placed),
                "signature query FindByStatus filters by status"
            );

            var placedCount = await db.Orders.CountByStatus(OrderStatus.Placed);
            Expect(placedCount >= 2, "signature query CountByStatus counts");

            var largeOrders = await db.Orders.LargeOrders(OrderStatus.Placed, 1000m);
            Expect(
                largeOrders.Any(order => order.Id == large)
                    && largeOrders.All(order => order.Total.Amount > 1000m),
                "[Query] LargeOrders filters by status and amount"
            );
            Console.WriteLine(
                $"[Query] LargeOrders: {largeOrders.Count} order(s), first {largeOrders[0].Number.Value}"
            );

            var atLeast = await CountThroughPort(db.Orders, 5000m);
            Expect(atLeast >= 2, "SQL query through the domain port IOrderReports counts");

            var drafts = await db.Orders.DraftsOf(customerId);
            Expect(
                drafts.Count == 1 && drafts[0].Id == draft,
                "the hand-written DraftsOf returns the draft"
            );

            var customer = await db.Customers.FindByName(customerName);
            Expect(customer?.Id == customerId, "second repository: FindByName");

            await FunctionsAsync(db, run, large);

            await using (var transaction = await db.BeginTransactionAsync())
            {
                var locked = await db.Orders.LockPendingOf(customerName, OrderStatus.Placed);
                Expect(
                    locked.Count == 2 && locked[0].Id == large,
                    "SQL query with a join and SKIP LOCKED returns the placed orders"
                );
                Console.WriteLine($"SQL LockPendingOf: {locked.Count} order(s) locked");

                db.Orders.Delete(drafts[0]);
                await transaction.CommitAsync();
            }
        }

        await using (var session = factory.OpenSession())
        {
            var db = new OrderingSession(session);

            Expect(await db.Orders.GetAsync(draft) is null, "Delete removed the draft");
        }
    }

    // The function slice: each case in both styles, which must return the same rows.
    private static async Task FunctionsAsync(OrderingSession db, string run, OrderId large)
    {
        var lowerMember = await db.Customers.NamedLowerMember($"ana-{run}");
        var lowerFunction = await db.Customers.NamedLowerFunction($"ana-{run}");
        Expect(
            lowerMember.Count == 1
                && lowerFunction.Count == 1
                && lowerMember[0].Name == $"Ana-{run}",
            "c.Name.ToLower() == name and lower(c.Name) == name agree"
        );

        var prefixMember = await db.Customers.NamedFromMember($"Ana-{run}");
        var prefixFunction = await db.Customers.NamedLikeFunction($"Ana-{run}%");
        Expect(
            prefixMember.Count == 1 && prefixFunction.Count == 1,
            "c.Name.StartsWith(prefix) and like(c.Name, pattern) agree"
        );

        var upper = await db.Customers.NamedUpperDeclared($"ANA-{run.ToUpperInvariant()}");
        Expect(upper.Count == 1, "the declared upper(c.Name) == name runs");

        var notesMember = await db.Orders.NotesOrMember($"none-{run}", $"none-{run}");
        var notesFunction = await db.Orders.NotesOrFunction($"none-{run}", $"none-{run}");
        Expect(
            notesMember.Any(order => order.Id == large) && notesMember.Count == notesFunction.Count,
            "(o.Notes ?? fallback) == text and coalesce(o.Notes, fallback) == text agree"
        );
    }

    // The application sees only the domain port; the generated repository implements it.
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1859:Use concrete types when possible for improved performance",
        Justification = "The point is to call the repository through the domain port."
    )]
    private static ValueTask<long> CountThroughPort(IOrderReports reports, decimal minimum) =>
        reports.CountAtLeast(minimum);

    private static Order NewOrder(OrderId id, string number, decimal amount) =>
        new(id, OrderNumber.From(number), Money.From(amount, CurrencyCode.From("brl")));

    private static void Expect(bool condition, string expectation)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"EXPECTED: {expectation}");
        }

        Console.WriteLine($"ok: {expectation}");
    }
}
