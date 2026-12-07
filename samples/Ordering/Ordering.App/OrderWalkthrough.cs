using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Sessions;

namespace Ordering.App;

/// <summary>
/// The life of orders through the hosted session API: create, reload, change, delete, refuse a stale
/// update, roll back, point to customers, and manage lines. Each step checks and reports what it saw.
/// </summary>
public sealed class OrderWalkthrough(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    WalkthroughExitCode exitCode
) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RunAsync<AddOrder>(stoppingToken);
            await RunAsync<LoadOrderTwice>(stoppingToken);
            await RunAsync<AnnotateOrder>(stoppingToken);
            await RunAsync<DeleteOrder>(stoppingToken);
            await RunAsync<RefuseAStaleUpdate>(stoppingToken);
            await RunAsync<RollBackOrder>(stoppingToken);
            await RunAsync<OrderForCustomers>(stoppingToken);
            await RunAsync<OrderWithLines>(stoppingToken);

            Console.WriteLine("Ordering walkthrough completed.");
        }
        catch (ExpectationFailedException failure)
        {
            Console.Error.WriteLine($"FAILED: {failure.Message}");
            exitCode.Value = ExitCode.ExpectationFailed;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine($"UNEXPECTED: {error}");
            exitCode.Value = ExitCode.Unexpected;
        }
        finally
        {
            lifetime.StopApplication();
        }
    }

    private async Task RunAsync<TStep>(CancellationToken cancellationToken)
        where TStep : IOrderWalkthroughStep
    {
        await using var scope = scopes.CreateAsyncScope();
        var step = scope.ServiceProvider.GetRequiredService<TStep>();

        await step.RunAsync(cancellationToken);
    }
}

public sealed class WalkthroughExitCode
{
    public ExitCode Value { get; set; }
}

public sealed class WalkthroughState
{
    public OrderId OrderId { get; } = OrderId.From(Guid.NewGuid());
}

public interface IOrderWalkthroughStep
{
    Task RunAsync(CancellationToken cancellationToken);
}

public sealed class AddOrder(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = new Order(
            state.OrderId,
            OrderNumber.From("2026-0001"),
            Money.From(99.90m, CurrencyCode.From("brl"))
        );

        await using var transaction = await session.BeginTransactionAsync(cancellationToken);

        session.Add(order);

        await transaction.CommitAsync(cancellationToken);

        Report.Write($"Added order {order.Number.Value} ({order.Id.Value}) and committed");
    }
}

public sealed class LoadOrderTwice(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var first = Expect.Found(
            await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken),
            "Order not found."
        );

        var second = await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken);

        Expect.That(first.Number.Value == "2026-0001", "The order number was not hydrated.");
        Expect.That(first.Total.Amount == 99.90m, "The order total was not hydrated.");
        Expect.That(ReferenceEquals(first, second), "The second Get returned another instance.");

        Report.Write("Loaded it in a new session; the second Get returned the same instance");
    }
}

public sealed class AnnotateOrder(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken),
            "Order not found."
        );

        order.Annotate("Leave at the front desk");

        await session.FlushAsync(cancellationToken);

        Report.Write("Annotated it and flushed");
    }
}

public sealed class DeleteOrder(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken),
            "Order not found."
        );

        Expect.That(order.Notes == "Leave at the front desk", "The annotation was not persisted.");

        session.Delete(order);

        Expect.That(
            await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken) is null,
            "A deleted order was still returned by Get."
        );

        await session.FlushAsync(cancellationToken);

        Report.Write("Deleted it and flushed");
    }
}

public sealed class RefuseAStaleUpdate(ISession seed, IServiceScopeFactory scopes)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var contested = new Order(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From("2026-0004"),
            Money.From(30m, CurrencyCode.From("BRL"))
        );

        seed.Add(contested);

        await seed.FlushAsync(cancellationToken);

        // Unlike the other steps, this scenario needs independent scoped units of work to hold the
        // same version concurrently; resolving twice from this step's scope would return one session.
        await using (var firstScope = scopes.CreateAsyncScope())
        await using (var secondScope = scopes.CreateAsyncScope())
        {
            var first = firstScope.ServiceProvider.GetRequiredService<ISession>();
            var second = secondScope.ServiceProvider.GetRequiredService<ISession>();

            var winner = Expect.Found(
                await first.GetAsync<Order, OrderId>(contested.Id, cancellationToken),
                "Order not found."
            );

            var loser = Expect.Found(
                await second.GetAsync<Order, OrderId>(contested.Id, cancellationToken),
                "Order not found."
            );

            winner.Annotate("Updated first");

            await first.FlushAsync(cancellationToken);

            Expect.That(
                winner.Version == 1,
                $"The first update should have made version 1, not {winner.Version}."
            );

            Report.Write(
                "Two sessions loaded an order; the first updated it and its version became 1"
            );

            loser.Annotate("Updated second");

            try
            {
                await second.FlushAsync(cancellationToken);

                throw new ExpectationFailedException("The stale update was not refused.");
            }
            catch (StaleObjectStateException stale)
            {
                Expect.That(
                    stale.EntityType == typeof(Order),
                    "The refusal names another entity type."
                );
                Expect.That(
                    stale.Identifier.Equals(contested.Id),
                    "The refusal names another order."
                );
            }
        }

        await using var checkScope = scopes.CreateAsyncScope();
        var check = checkScope.ServiceProvider.GetRequiredService<ISession>();

        var stored = Expect.Found(
            await check.GetAsync<Order, OrderId>(contested.Id, cancellationToken),
            "Order not found."
        );

        Expect.That(stored.Notes == "Updated first", "The refused update overwrote the first one.");
        Expect.That(stored.Version == 1, "The refused update changed the stored version.");

        Report.Write(
            "The second session's update was refused (StaleObjectStateException); the first one's stands"
        );
    }
}

public sealed class RollBackOrder(ISession session) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = new Order(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From("2026-0002"),
            Money.From(10m, CurrencyCode.From("BRL"))
        );

        await using var transaction = await session.BeginTransactionAsync(cancellationToken);

        session.Add(order);

        await session.FlushAsync(cancellationToken);
        await transaction.RollbackAsync(cancellationToken);

        Report.Write("Added another order, flushed it and rolled the transaction back");
    }
}

public sealed class OrderForCustomers(ISession session) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var ana = new Customer(CustomerId.From(Guid.NewGuid()), "Ana");
        var bia = new Customer(CustomerId.From(Guid.NewGuid()), "Bia");
        var order = new Order(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From("2026-0003"),
            Money.From(25m, CurrencyCode.From("BRL"))
        );

        order.PlaceFor(ana);
        session.Add(order);
        session.Add(ana);
        session.Add(bia);

        await session.FlushAsync(cancellationToken);

        Expect.That(order.CustomerId == ana.Id, "The order did not keep its customer id.");

        order.PlaceFor(bia);

        await session.FlushAsync(cancellationToken);

        session.Delete(order);
        session.Delete(ana);
        session.Delete(bia);

        await session.FlushAsync(cancellationToken);

        Report.Write("Created, re-pointed and deleted an order and two customers");
    }
}

public sealed class OrderWithLines(ISession session) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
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
        session.Add(order);

        await session.FlushAsync(cancellationToken);

        order.RemoveLine(order.Lines.Single(line => line.Id == drop.Id));

        await session.FlushAsync(cancellationToken);

        session.Delete(order);

        await session.FlushAsync(cancellationToken);

        Report.Write("Created an order with lines, removed an orphan and deleted the aggregate");
    }
}

internal static class Report
{
    public static void Write(string step) => Console.WriteLine($"  ok  {step}");
}
