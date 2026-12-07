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
