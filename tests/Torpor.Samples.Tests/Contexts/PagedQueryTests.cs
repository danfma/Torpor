using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Ledgers;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Samples.Tests.Contexts;

/// <summary>
/// A <c>Page</c> over the fake database (ADR-0023, Amendment 5): the query sends the statement,
/// with the same parameters in the same order, that the criteria's <c>Skip</c> and <c>Take</c> send.
/// </summary>
public sealed class PagedQueryTests
{
    private static readonly OrderId[] Ids =
    [
        OrderId.From(Guid.Parse("a0000000-0000-0000-0000-000000000001")),
        OrderId.From(Guid.Parse("a0000000-0000-0000-0000-000000000002")),
    ];

    [Test]
    [Arguments(0, 2)]
    [Arguments(2, 2)]
    [Arguments(0, 0)]
    public async Task APageOfAQuerySendsTheSkipAndTakeOfItsCriteria(int skip, int take)
    {
        var generated = await Sent(context =>
            ((IDraftOrders)context.Orders).ListAsync(Ids, skip, take)
        );

        var written = await Sent(context =>
            context
                .Session.Query<Order>()
                .Where(OrderColumns.Id.In(Ids))
                .Where(OrderColumns.Status.Eq(OrderStatus.Draft))
                .OrderBy(OrderColumns.Number)
                .OrderBy(OrderColumns.Id.Desc())
                .Skip(skip)
                .Take(take)
                .ListAsync()
        );

        await Assert.That(generated).IsEqualTo(written);
        await Assert.That(generated.Sql).Contains(" LIMIT ");
    }

    /// <summary>The total is counted with the filter of the pages, and with no paging.</summary>
    [Test]
    public async Task TheCountOfTheDraftsSendsTheFilterOfTheirPages()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("count", 3L)]);
        scenario.Database.ReturnsRow([("count", 3L)]);

        await ((IDraftOrders)new OrderingSession(session).Orders).CountAsync(Ids);

        await session
            .Query<Order>()
            .Where(OrderColumns.Id.In(Ids))
            .Where(OrderColumns.Status.Eq(OrderStatus.Draft))
            .CountAsync();

        var commands = scenario.Database.Commands;

        await Assert.That(commands[0].Sql).IsEqualTo(commands[1].Sql);
        await Assert.That(commands[0].ParameterText).IsEqualTo(commands[1].ParameterText);
    }

    [Test]
    public async Task APageOfASignatureQuerySendsTheSkipAndTakeOfItsCriteria()
    {
        var generated = await SentToLedgers(book => book.Ledgers.Paged(Page.Of(4, 2)));

        var written = await SentToLedgers(book =>
            book.Session.Query<Ledger>().Skip(4).Take(2).ListAsync()
        );

        await Assert.That(generated).IsEqualTo(written);
        await Assert.That(generated.Sql).Contains(" OFFSET ");
    }

    [Test]
    public async Task TheDefaultPageIsRefusedBeforeAnyStatement()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;

        await Assert
            .That(async () => await ledgers.Paged(default))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("default(Page) is not a page");

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    private static async Task<(string Sql, string Parameters)> Sent(
        Func<OrderingSession, ValueTask<IList<Order>>> call
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow();
        await call(new OrderingSession(session));

        var command = scenario.Database.Commands.Single();

        return (command.Sql, command.ParameterText);
    }

    private static async Task<(string Sql, string Parameters)> SentToLedgers(
        Func<LedgerBook, ValueTask<IList<Ledger>>> call
    )
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow();
        await call(new LedgerBook(session));

        var command = scenario.Database.Commands.Single();

        return (command.Sql, command.ParameterText);
    }
}
