using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Orders;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

namespace Ordering.App;

/// <summary>
/// The life of orders through the hosted session API: create, reload, change, project, delete,
/// refuse a stale update, roll back, point to customers, and manage lines. Each step checks and
/// reports what it saw.
/// </summary>
public sealed class OrderWalkthrough(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    WalkthroughExitCode exitCode
) : BackgroundService
{
    private readonly TenantIdentifier _walkthroughTenant = TenantIdentifier.From(Guid.NewGuid());

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await RunAsync<AddOrder>(stoppingToken);
            await RunAsync<LoadOrderTwice>(stoppingToken);
            await RunAsync<AnnotateOrder>(stoppingToken);
            await RunAsync<VerifyAnnotation>(stoppingToken);
            await RunAsync<SummarizeOrder>(stoppingToken);
            await RunAsync<DeleteOrder>(stoppingToken);
            await RunAsync<VerifyDeletedOrder>(stoppingToken);
            await RunAsync<RefuseAStaleUpdate>(stoppingToken);
            await RunAsync<RollBackOrder>(stoppingToken);
            await RunAsync<VerifyRolledBackOrder>(stoppingToken);
            await RunAsync<CreateOrderForCustomer>(stoppingToken);
            await RunAsync<LoadCustomer>(stoppingToken);
            await RunAsync<RePointOrder>(stoppingToken);
            await RunAsync<VerifyRePointedOrder>(stoppingToken);
            await RunAsync<RenameCustomer>(stoppingToken);
            await RunAsync<VerifyRenamedCustomer>(stoppingToken);
            await RunAsync<DeleteOrderAndCustomers>(stoppingToken);
            await RunAsync<CreateOrderWithLines>(stoppingToken);
            await RunAsync<LoadTwoLines>(stoppingToken);
            await RunAsync<RemoveLine>(stoppingToken);
            await RunAsync<VerifyRemovedLine>(stoppingToken);
            await RunAsync<LoadOneLine>(stoppingToken);
            await RunAsync<DeleteOrderWithLines>(stoppingToken);
            await RunAsync<VerifyDeletedOrderWithLines>(stoppingToken);
            await RunAsync<CreateOrdersForABatch>(stoppingToken);
            await RunAsync<LoadLinesInABatch>(stoppingToken);
            await RunAsync<FetchLinesWithTheOrders>(stoppingToken);
            await RunAsync<DeleteOrdersOfABatch>(stoppingToken);
            await RunAsync<SeedDraftOrders>(stoppingToken);
            await RunAsync<PagedDraftOrders>(stoppingToken);
            await RunAsync<VerifyDeletedDraftOrders>(stoppingToken);
            await RunAsync<QueryThroughTheContext>(stoppingToken);
            await VerifyTenantNotesAsync(stoppingToken);

            Console.WriteLine("Ordering walkthrough completed.");
        }
        catch (ExpectationFailedException failure)
        {
            Console.Error.WriteLine($"FAILED: {failure.Message}");
            exitCode.Value = ExitCode.ExpectationFailed;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Ctrl+C is the host's normal shutdown path, not an unexpected walkthrough failure.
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
        scope.ServiceProvider.GetRequiredService<ScopedTenant>().Authorize(_walkthroughTenant);
        var step = scope.ServiceProvider.GetRequiredService<TStep>();

        await step.RunAsync(cancellationToken);
    }

    private async Task VerifyTenantNotesAsync(CancellationToken cancellationToken)
    {
        var otherTenant = TenantIdentifier.From(Guid.NewGuid());
        var id = Guid.NewGuid();

        // Identical identifiers are deliberately persisted for two tenants, in fresh hosted scopes.
        foreach (
            var (tenant, text) in new[] { (_walkthroughTenant, "A note"), (otherTenant, "B note") }
        )
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ScopedTenant>().Authorize(tenant);
            var session = scope.ServiceProvider.GetRequiredService<ISession>();
            var note = new OrderNote(id, text);
            session.Add(note);
            Expect.That(
                note.Tenant == tenant.Value,
                "Add fills the authorized tenant on an order note."
            );
            await session.FlushAsync(cancellationToken);
        }

        foreach (
            var (tenant, text) in new[] { (_walkthroughTenant, "A note"), (otherTenant, "B note") }
        )
        {
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ScopedTenant>().Authorize(tenant);
            var session = scope.ServiceProvider.GetRequiredService<ISession>();
            var note = await session.GetAsync<OrderNote, Guid>(id, cancellationToken);
            Expect.That(
                note is not null && note.Text == text && note.Tenant == tenant.Value,
                "A fresh hosted scope loads only its tenant's overlapping order note."
            );
            var query = session.Query<OrderNote>().Where(OrderNoteColumns.Id.Eq(id));
            Expect.That(
                await query.CountAsync(cancellationToken) == 1,
                "Tenant-qualified note count excludes the other tenant."
            );
            session.Delete(note!);
            await session.FlushAsync(cancellationToken);
        }
    }
}

public sealed class WalkthroughExitCode
{
    public ExitCode Value { get; set; }
}

public sealed class WalkthroughState
{
    public OrderId OrderId { get; } = OrderId.From(Guid.NewGuid());

    public OrderId CustomerOrderId { get; } = OrderId.From(Guid.NewGuid());

    public OrderId RolledBackOrderId { get; } = OrderId.From(Guid.NewGuid());

    public CustomerId AnaId { get; } = CustomerId.From(Guid.NewGuid());

    public CustomerId BiaId { get; } = CustomerId.From(Guid.NewGuid());

    /// <summary>The row version (PostgreSQL's <c>xmin</c>) the first customer held after it was renamed.</summary>
    public uint AnaRowVersion { get; set; }

    public OrderId LinesOrderId { get; } = OrderId.From(Guid.NewGuid());

    public Guid KeptLineId { get; } = Guid.NewGuid();

    public Guid RemovedLineId { get; } = Guid.NewGuid();

    public OrderId FirstBatchedOrderId { get; } = OrderId.From(Guid.NewGuid());

    public OrderId SecondBatchedOrderId { get; } = OrderId.From(Guid.NewGuid());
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
        Expect.That(first.Total.Currency.Value == "BRL", "The order currency was not hydrated.");
        Expect.That(first.Status == OrderStatus.Draft, "A new order should be a draft.");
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

public sealed class VerifyAnnotation(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken),
            "Order not found."
        );

        Expect.That(
            order.Notes == "Leave at the front desk",
            $"Expected notes 'Leave at the front desk' but found '{order.Notes}'."
        );
        Expect.That(order.Number.Value == "2026-0001", "The update changed the order number.");

        Report.Write("Reloaded it in a new session: the notes persisted");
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

public sealed class VerifyDeletedOrder(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        Expect.That(
            await session.GetAsync<Order, OrderId>(state.OrderId, cancellationToken) is null,
            "The deleted order is still in the database."
        );

        Report.Write("Looked it up in a new session: it is gone");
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
            AuthorizeScope(firstScope.ServiceProvider);
            AuthorizeScope(secondScope.ServiceProvider);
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
        AuthorizeScope(checkScope.ServiceProvider);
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

    private void AuthorizeScope(IServiceProvider services)
    {
        // The walkthrough authorizes the scope of every step before resolving it, so the seed
        // session always carries the tenant the two contending scopes must share.
        var tenant = seed.TenantIdentifier
            ?? throw new InvalidOperationException(
                "The seed session has no tenant: the step's scope was not authorized before it ran."
            );

        services.GetRequiredService<ScopedTenant>().Authorize(tenant);
    }
}

public sealed class RollBackOrder(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = new Order(
            state.RolledBackOrderId,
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

public sealed class VerifyRolledBackOrder(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        Expect.That(
            await session.GetAsync<Order, OrderId>(state.RolledBackOrderId, cancellationToken)
                is null,
            "The rolled back order is still in the database."
        );

        Report.Write("Looked it up in a new session: it is absent");
    }
}

public sealed class CreateOrderForCustomer(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var ana = new Customer(state.AnaId, "Ana");
        var bia = new Customer(state.BiaId, "Bia");
        var order = new Order(
            state.CustomerOrderId,
            OrderNumber.From("2026-0003"),
            Money.From(25m, CurrencyCode.From("BRL"))
        );

        order.PlaceFor(ana);

        // The order is added before its customers; the flush still inserts the customers first.
        session.Add(order);
        session.Add(ana);
        session.Add(bia);

        await session.FlushAsync(cancellationToken);

        Report.Write("Created two customers and an order for the first, in one flush");
    }
}

public sealed class LoadCustomer(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(state.CustomerOrderId, cancellationToken),
            "Order not found."
        );

        Expect.That(order.CustomerId == state.AnaId, "The order did not keep its customer id.");

        // Reading a reference never runs a query: a loaded order holds its customer's key only.
        Expect.That(order.Customer.HasValue, "The order has no customer reference.");
        Expect.That(!order.Customer.IsLoaded, "Reading an order loaded its customer implicitly.");

        // Loading the customer is a session call, never a getter: one statement, then the reference
        // holds the target.
        await session.InitializeAsync(order, OrderAssociations.Customer, cancellationToken);

        Expect.That(order.Customer.IsLoaded, "The customer was not loaded.");
        Expect.That(order.Customer.Target.Name == "Ana", "The customer was not hydrated.");

        var tracked = await session.GetAsync<Customer, CustomerId>(
            order.Customer.Key,
            cancellationToken
        );

        Expect.That(
            ReferenceEquals(order.Customer.Target, tracked),
            "The reference loaded another instance than the one the session tracks."
        );

        Report.Write(
            "Reloaded the order: its customer id read without a query, and the customer loaded with InitializeAsync"
        );
    }
}

public sealed class RePointOrder(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(state.CustomerOrderId, cancellationToken),
            "Order not found."
        );

        var customer = Expect.Found(
            await session.GetAsync<Customer, CustomerId>(state.BiaId, cancellationToken),
            "Customer not found."
        );

        order.PlaceFor(customer);

        // Only the foreign key column is written; the customers are untouched.
        await session.FlushAsync(cancellationToken);

        Report.Write("Re-pointed the order to the second customer and flushed");
    }
}

public sealed class VerifyRePointedOrder(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var reloaded = Expect.Found(
            await session.GetAsync<Order, OrderId>(state.CustomerOrderId, cancellationToken),
            "Order not found."
        );

        Expect.That(reloaded.CustomerId == state.BiaId, "The re-pointed customer was not stored.");

        Report.Write("Reloaded the order in a new session: the re-pointed customer was stored");
    }
}

/// <summary>
/// The customers table has no version column: the customer maps PostgreSQL's <c>xmin</c> as a
/// database-generated version (ADR-0016). A rename moves it, and the flush brings the new value back.
/// </summary>
public sealed class RenameCustomer(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var ana = Expect.Found(
            await session.GetAsync<Customer, CustomerId>(state.AnaId, cancellationToken),
            "Customer not found."
        );

        var before = ana.RowVersion;

        ana.Rename("Ana Maria");

        await session.FlushAsync(cancellationToken);

        Expect.That(ana.RowVersion != before, "The row version did not move with the update.");

        state.AnaRowVersion = ana.RowVersion;

        Report.Write(
            "Renamed the first customer: its row version moved and the flush read it back"
        );
    }
}

public sealed class VerifyRenamedCustomer(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var ana = Expect.Found(
            await session.GetAsync<Customer, CustomerId>(state.AnaId, cancellationToken),
            "Customer not found."
        );

        Expect.That(ana.Name == "Ana Maria", "The new name was not stored.");
        Expect.That(
            ana.RowVersion == state.AnaRowVersion,
            "The row version the flush returned is not the one the database holds."
        );

        Report.Write(
            "Reloaded the customer in a new session: the row version is the one it was given"
        );
    }
}

public sealed class DeleteOrderAndCustomers(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        session.Delete(
            Expect.Found(
                await session.GetAsync<Customer, CustomerId>(state.AnaId, cancellationToken),
                "Customer not found."
            )
        );
        session.Delete(
            Expect.Found(
                await session.GetAsync<Customer, CustomerId>(state.BiaId, cancellationToken),
                "Customer not found."
            )
        );
        session.Delete(
            Expect.Found(
                await session.GetAsync<Order, OrderId>(state.CustomerOrderId, cancellationToken),
                "Order not found."
            )
        );

        // The flush deletes the order before the customers it points to, whatever mark order was used.
        await session.FlushAsync(cancellationToken);

        Report.Write("Deleted the order and both customers in one flush");
    }
}

public sealed class CreateOrderWithLines(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = new Order(
            state.LinesOrderId,
            OrderNumber.From("2026-0005"),
            Money.From(40m, CurrencyCode.From("BRL"))
        );

        order.AddLine(new OrderLine(state.KeptLineId, "Desk lamp", 1));
        order.AddLine(new OrderLine(state.RemovedLineId, "Spare bulb", 3));
        session.Add(order);

        // The foreign key requires the order to be inserted before its lines.
        await session.FlushAsync(cancellationToken);

        Report.Write(
            "Created an order with two lines in one flush: the order first, then its lines"
        );
    }
}

public sealed class LoadTwoLines(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public Task RunAsync(CancellationToken cancellationToken) =>
        LoadLines.RunAsync(session, state.LinesOrderId, expected: 2, cancellationToken);
}

public sealed class RemoveLine(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(state.LinesOrderId, cancellationToken),
            "Order not found."
        );

        await session.InitializeAsync(order.Lines, cancellationToken);

        order.RemoveLine(order.Lines.Single(line => line.Id == state.RemovedLineId));

        await session.FlushAsync(cancellationToken);

        Report.Write("Removed a line from the order and flushed");
    }
}

public sealed class VerifyRemovedLine(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        Expect.That(
            await session.GetAsync<OrderLine, Guid>(state.RemovedLineId, cancellationToken) is null,
            "The removed line is still in the database."
        );

        Report.Write("Removed a line from the order and flushed: its row is gone");
    }
}

public sealed class LoadOneLine(ISession session, WalkthroughState state) : IOrderWalkthroughStep
{
    public Task RunAsync(CancellationToken cancellationToken) =>
        LoadLines.RunAsync(session, state.LinesOrderId, expected: 1, cancellationToken);
}

public sealed class DeleteOrderWithLines(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        session.Delete(
            Expect.Found(
                await session.GetAsync<Order, OrderId>(state.LinesOrderId, cancellationToken),
                "Order not found."
            )
        );

        // The flush loads the remaining lines and deletes them before the order, as the FK requires.
        await session.FlushAsync(cancellationToken);

        Report.Write("Deleted the order and flushed its remaining line first");
    }
}

public sealed class VerifyDeletedOrderWithLines(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        Expect.That(
            await session.GetAsync<Order, OrderId>(state.LinesOrderId, cancellationToken) is null,
            "The deleted order is still in the database."
        );
        Expect.That(
            await session.GetAsync<OrderLine, Guid>(state.KeptLineId, cancellationToken) is null,
            "The line of the deleted order is still in the database."
        );

        Report.Write("Deleted the order: its remaining line was deleted with it");
    }
}

internal static class LoadLines
{
    public static async Task RunAsync(
        ISession session,
        OrderId orderId,
        int expected,
        CancellationToken cancellationToken
    )
    {
        var order = Expect.Found(
            await session.GetAsync<Order, OrderId>(orderId, cancellationToken),
            "Order not found."
        );

        Expect.That(!LazyCollections.IsInitialized(order.Lines), "The lines were loaded eagerly.");

        await session.InitializeAsync(order.Lines, cancellationToken);

        var lines = order.Lines.ToList();

        Expect.That(lines.Count == expected, $"Expected {expected} lines but found {lines.Count}.");
        Expect.That(
            lines.All(line => line.OrderId == orderId),
            "A line does not point back at its order."
        );

        Report.Write($"Reloaded the order: its {expected} line(s) loaded on demand");
    }
}

public static class OrderingWalkthroughServiceCollectionExtensions
{
    public static IServiceCollection AddOrderingWalkthrough(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<WalkthroughState>();
        services.AddSingleton<WalkthroughExitCode>();
        services.AddHostedService<OrderWalkthrough>();
        services.AddScoped<AddOrder>();
        services.AddScoped<LoadOrderTwice>();
        services.AddScoped<AnnotateOrder>();
        services.AddScoped<VerifyAnnotation>();
        services.AddScoped<SummarizeOrder>();
        services.AddScoped<DeleteOrder>();
        services.AddScoped<VerifyDeletedOrder>();
        services.AddScoped<RefuseAStaleUpdate>();
        services.AddScoped<RollBackOrder>();
        services.AddScoped<VerifyRolledBackOrder>();
        services.AddScoped<CreateOrderForCustomer>();
        services.AddScoped<LoadCustomer>();
        services.AddScoped<RePointOrder>();
        services.AddScoped<VerifyRePointedOrder>();
        services.AddScoped<RenameCustomer>();
        services.AddScoped<VerifyRenamedCustomer>();
        services.AddScoped<DeleteOrderAndCustomers>();
        services.AddScoped<CreateOrderWithLines>();
        services.AddScoped<LoadTwoLines>();
        services.AddScoped<CreateOrdersForABatch>();
        services.AddScoped<LoadLinesInABatch>();
        services.AddScoped<FetchLinesWithTheOrders>();
        services.AddScoped<DeleteOrdersOfABatch>();
        services.AddScoped<RemoveLine>();
        services.AddScoped<VerifyRemovedLine>();
        services.AddScoped<LoadOneLine>();
        services.AddScoped<DeleteOrderWithLines>();
        services.AddScoped<VerifyDeletedOrderWithLines>();
        services.AddSingleton<PagedDraftState>();
        services.AddScoped<SeedDraftOrders>();
        services.AddScoped<PagedDraftOrders>();
        services.AddScoped<VerifyDeletedDraftOrders>();
        services.AddScoped<QueryThroughTheContext>();

        return services;
    }
}

internal static class Report
{
    public static void Write(string step) => Console.WriteLine($"  ok  {step}");
}

public sealed class CreateOrdersForABatch(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var currency = CurrencyCode.From("BRL");
        var first = new Order(
            state.FirstBatchedOrderId,
            OrderNumber.From("2026-0007"),
            Money.From(10m, currency)
        );
        var second = new Order(
            state.SecondBatchedOrderId,
            OrderNumber.From("2026-0008"),
            Money.From(20m, currency)
        );

        first.AddLine(new OrderLine(Guid.NewGuid(), "Batch line A", 1));
        second.AddLine(new OrderLine(Guid.NewGuid(), "Batch line B", 2));
        second.AddLine(new OrderLine(Guid.NewGuid(), "Batch line C", 3));
        session.Add(first);
        session.Add(second);
        await session.FlushAsync(cancellationToken);

        Report.Write("Created two orders with lines for the batch loading step");
    }
}

public sealed class LoadLinesInABatch(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var orders = await session
            .Query<Order>()
            .Where(OrderColumns.Id.In(state.FirstBatchedOrderId, state.SecondBatchedOrderId))
            .ListAsync(cancellationToken);

        Expect.That(orders.Count == 2, "The criteria did not list the two orders.");

        Expect.That(
            orders.All(order => !LazyCollections.IsInitialized(order.Lines)),
            "A listed order's lines must stay lazy until read."
        );

        // BatchSize(25): reading the lines of the first order loads those of the second in the same statement.
        _ = orders[0].Lines.Count();

        Expect.That(
            LazyCollections.IsInitialized(orders[1].Lines),
            "The lines of the second order were not loaded with the first's (BatchSize)."
        );

        var total = orders.Sum(order => order.Lines.Count());

        Expect.That(total == 3, $"The batch loaded {total} lines, not 3.");

        Report.Write(
            "Read the lines of one listed order: the other order's lines came in the same statement"
        );
    }
}

public sealed class FetchLinesWithTheOrders(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        // Fetch: the lines of every listed order load with the list, in one more statement.
        var orders = await session
            .Query<Order>()
            .Where(OrderColumns.Id.In(state.FirstBatchedOrderId, state.SecondBatchedOrderId))
            .Fetch(OrderAssociations.Lines)
            .ListAsync(cancellationToken);

        Expect.That(orders.Count == 2, "The criteria did not list the two orders.");

        Expect.That(
            orders.All(order => LazyCollections.IsInitialized(order.Lines)),
            "A fetched order's lines must be loaded before they are read."
        );

        var total = orders.Sum(order => order.Lines.Count());

        Expect.That(total == 3, $"The fetch loaded {total} lines, not 3.");

        Report.Write(
            "Listed the two orders with their lines fetched: every bag was loaded before any read"
        );
    }
}

public sealed class DeleteOrdersOfABatch(ISession session, WalkthroughState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var id in new[] { state.FirstBatchedOrderId, state.SecondBatchedOrderId })
        {
            session.Delete(
                Expect.Found(
                    await session.GetAsync<Order, OrderId>(id, cancellationToken),
                    "Order not found."
                )
            );
        }

        await session.FlushAsync(cancellationToken);

        Report.Write("Deleted the two orders of the batch step with their lines");
    }
}
