using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Sessions;

namespace Ordering.App;

public sealed class PagedDraftState
{
    public OrderId FirstId { get; } = OrderId.From(Guid.NewGuid());

    public OrderId SecondId { get; } = OrderId.From(Guid.NewGuid());

    public OrderId ThirdId { get; } = OrderId.From(Guid.NewGuid());

    public OrderId[] Ids => [FirstId, SecondId, ThirdId];
}

public sealed class SeedDraftOrders(ISession session, PagedDraftState state) : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var orders = state.Ids.Select(
            (id, index) =>
                new Order(
                    id,
                    OrderNumber.From($"2026-PAGE-{index + 1}"),
                    Money.From(10m, CurrencyCode.From("BRL"))
                )
        );

        foreach (var order in orders)
        {
            session.Add(order);
        }

        await session.FlushAsync(cancellationToken);

        Report.Write("Seeded three draft orders and flushed them for paging in a new scope");
    }
}

public sealed class PagedDraftOrders(ISession session, IDraftOrders drafts, PagedDraftState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var ids = state.Ids;
        var first = await drafts.ListAsync(ids, 0, 2, cancellationToken);
        var second = await drafts.ListAsync(ids, 2, 2, cancellationToken);
        var total = await drafts.CountAsync(ids, cancellationToken);

        Expect.That(
            first.Count == 2 && second.Count == 1 && total == 3,
            "Draft paging/count is incorrect."
        );

        Expect.That(
            first[0].Id == state.FirstId
                && first[1].Id == state.SecondId
                && second[0].Id == state.ThirdId,
            "Draft pages have incorrect ids/order or overlap."
        );

        Expect.That(
            first[0].Number.Value == "2026-PAGE-1"
                && first[1].Number.Value == "2026-PAGE-2"
                && second[0].Number.Value == "2026-PAGE-3",
            "Draft pages have incorrect order numbers."
        );

        Expect.That(
            !first.Select(order => order.Id).Intersect(second.Select(order => order.Id)).Any(),
            "Draft pages overlap."
        );

        Expect.That(
            first.Concat(second).All(order => order.Status == OrderStatus.Draft),
            "Page contains a non-draft."
        );

        Expect.That(
            ReferenceEquals(
                first[0],
                await session.GetAsync<Order, OrderId>(first[0].Id, cancellationToken)
            ),
            "Page lost identity."
        );

        Expect.That(
            first.Concat(second).All(order => !LazyCollections.IsInitialized(order.Lines)),
            "Draft lines were loaded eagerly."
        );

        await session.InitializeAsync(first[0].Lines, cancellationToken);

        Expect.That(
            LazyCollections.IsInitialized(first[0].Lines),
            "Draft lines did not initialize."
        );

        Expect.That(!first[0].Lines.Any(), "Unexpected draft lines.");

        foreach (var order in first.Concat(second))
        {
            session.Delete(order);
        }

        await session.FlushAsync(cancellationToken);

        Report.Write(
            "Paged draft orders through the persistence repository; count ignored paging and identity stayed shared"
        );
    }
}

public sealed class VerifyDeletedDraftOrders(ISession session, PagedDraftState state)
    : IOrderWalkthroughStep
{
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        foreach (var id in state.Ids)
        {
            Expect.That(
                await session.GetAsync<Order, OrderId>(id, cancellationToken) is null,
                "A seeded draft order is still in the database."
            );
        }

        Report.Write("Looked up the paged drafts in a new scope: every seeded row is gone");
    }
}
