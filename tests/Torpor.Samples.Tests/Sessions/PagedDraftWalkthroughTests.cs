using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Ordering.App;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Hosting;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;

namespace Torpor.Samples.Tests.Sessions;

public sealed class PagedDraftWalkthroughTests
{
    [Test]
    public async Task SeedsDraftOrdersInAScopedStepAndCommitsTheirRows()
    {
        var scenario = new SessionScenario();
        var services = ServicesFor(scenario);

        await using var provider = services.BuildServiceProvider();

        await RunStepAsync(provider, services, "SeedDraftOrders");

        var inserts = scenario.Database.Persisted.Where(command =>
            command.Sql.StartsWith("INSERT INTO \"orders\"", StringComparison.Ordinal)
        );

        await Assert.That(inserts.Count()).IsEqualTo(3);
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit,close");
    }

    [Test]
    public async Task PagesStoredDraftsThroughTheDomainPortAndDeletesTheSeededRows()
    {
        var scenario = new SessionScenario();
        var services = ServicesFor(scenario);

        services.AddScoped<IDraftOrders>(scope =>
            new OrderingSession(scope.GetRequiredService<ISession>()).Orders
        );

        await using var provider = services.BuildServiceProvider();
        var state = provider.GetRequiredService<PagedDraftState>();

        scenario.Database.ReturnsRows(
            DraftRow(state.FirstId, "2026-PAGE-1"),
            [DraftRow(state.SecondId, "2026-PAGE-2").Select(column => column.Value).ToArray()]
        );

        scenario.Database.ReturnsRow(DraftRow(state.ThirdId, "2026-PAGE-3"));
        scenario.Database.ReturnsRow([("count", 3L)]);
        scenario.Database.ReturnsNoOrderLines();
        scenario.Database.ReturnsNoOrderLines();
        scenario.Database.ReturnsNoOrderLines();

        await RunStepAsync(provider, services, "PagedDraftOrders");

        var commands = scenario.Database.Commands;

        await Assert.That(commands[0].Sql).Contains("ORDER BY \"number\" ASC, \"id\" DESC LIMIT");
        await Assert.That(commands[0].Sql).Contains("\"status\" = $4");
        await Assert.That(commands[1].Sql).Contains("OFFSET");
        await Assert.That(commands[2].Sql).StartsWith("SELECT COUNT(*)");
        await Assert.That(commands[2].Sql.Contains("LIMIT", StringComparison.Ordinal)).IsFalse();
        await Assert.That(commands[2].Sql.Contains("OFFSET", StringComparison.Ordinal)).IsFalse();

        await Assert
            .That(
                commands.Count(command =>
                    command.Sql.StartsWith("SELECT", StringComparison.Ordinal)
                )
            )
            // Two pages and the count, then the lines of the three deleted orders in one batch (ADR-0017).
            .IsEqualTo(4);

        await Assert
            .That(
                scenario.Database.Persisted.Count(command =>
                    command.Sql.StartsWith("DELETE", StringComparison.Ordinal)
                )
            )
            .IsEqualTo(3);
    }

    [Test]
    public async Task VerifiesDeletedDraftOrdersWithDatabaseReadsInANewScope()
    {
        var scenario = new SessionScenario();
        var services = ServicesFor(scenario);

        await using var provider = services.BuildServiceProvider();

        await RunStepAsync(provider, services, "SeedDraftOrders");

        scenario.Database.ReturnsNoRow();
        scenario.Database.ReturnsNoRow();
        scenario.Database.ReturnsNoRow();

        await RunStepAsync(provider, services, "VerifyDeletedDraftOrders");

        await Assert
            .That(
                scenario.Database.Commands.Count(command =>
                    command.Sql.StartsWith("SELECT", StringComparison.Ordinal)
                )
            )
            .IsEqualTo(3);

        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin,commit,close,open,close");
    }

    private static (string Name, object? Value)[] DraftRow(OrderId id, string number) =>
        OrderRows
            .Columns(id.Value, "draft", null, null)
            .Select(column => column.Name == "number" ? (column.Name, (object?)number) : column)
            .ToArray();

    private static ServiceCollection ServicesFor(SessionScenario scenario)
    {
        var services = new ServiceCollection();

        services.AddTorpor(scenario.Factory.Provider, SessionScenario.RegisterOrdersAndLabels);
        services.AddOrderingWalkthrough();

        return services;
    }

    private static async Task RunStepAsync(
        ServiceProvider provider,
        ServiceCollection services,
        string name
    )
    {
        var descriptor = services.SingleOrDefault(service => service.ServiceType.Name == name)
            ?? throw new InvalidOperationException(
                $"The hosted walkthrough is missing the {name} step."
            );

        await Assert.That(descriptor.Lifetime).IsEqualTo(ServiceLifetime.Scoped);

        await using var scope = provider.CreateAsyncScope();

        var step = (IOrderWalkthroughStep)
            scope.ServiceProvider.GetRequiredService(descriptor.ServiceType);

        await step.RunAsync(CancellationToken.None);
    }
}
