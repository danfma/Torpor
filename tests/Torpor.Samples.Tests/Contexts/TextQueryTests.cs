using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Ledgers;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Samples.Tests.Contexts;

/// <summary>
/// The sample's <c>[Query]</c> methods over the fake database (ADR-0023, slice 3): each sends the
/// statement, with the same parameters in the same order, that the criteria written by hand sends.
/// </summary>
public sealed class TextQueryTests
{
    private static readonly Guid First = Guid.Parse("a0000000-0000-0000-0000-000000000001");
    private static readonly Guid Second = Guid.Parse("a0000000-0000-0000-0000-000000000002");
    private static readonly Guid Buyer = Guid.Parse("c0000000-0000-0000-0000-000000000001");

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(3)]
    public async Task ContainsSendsTheCriteriaOfInWhateverTheNumberOfValues(int count)
    {
        var ids = Enumerable.Range(0, count).Select(_ => OrderId.From(First)).ToArray();

        var generated = await Sent(context => context.Orders.InStatus(ids, OrderStatus.Draft));

        var written = await Sent(context =>
            context
                .Session.Query<Order>()
                .Where(
                    Restrictions.And(
                        OrderColumns.Id.In(ids),
                        OrderColumns.Status.Eq(OrderStatus.Draft)
                    )
                )
                .OrderBy(OrderColumns.Number)
                .OrderBy(OrderColumns.Id.Desc())
                .ListAsync()
        );

        await Assert.That(generated).IsEqualTo(written);
        await Assert.That(generated.Sql).EndsWith(" ORDER BY \"number\" ASC, \"id\" DESC");
    }

    [Test]
    public async Task AComponentMemberIsComparedAndOrderedAndTheCollectionIsFetchedAfterTheRows()
    {
        var customer = CustomerId.From(Buyer);

        var generated = await Fetched(context =>
            context.Orders.LargestOfCustomer(customer, 10m, OrderAssociations.Lines)
        );

        var written = await Fetched(context =>
            context
                .Session.Query<Order>()
                .Where(
                    Restrictions.And(
                        OrderColumns.CustomerId.Eq(customer),
                        OrderColumns.TotalAmount.Ge(10m)
                    )
                )
                .OrderBy(OrderColumns.TotalAmount.Desc())
                .OrderBy(OrderColumns.Number)
                .Fetch(OrderAssociations.Lines)
                .ListAsync()
        );

        await Assert.That(generated.Count).IsEqualTo(2);
        await Assert.That(string.Join("\n", generated)).IsEqualTo(string.Join("\n", written));

        await Assert
            .That(generated[0])
            .Contains(
                "WHERE \"customer_id\" = $1 AND \"total_amount\" >= $2 ORDER BY \"total_amount\" DESC, \"number\" ASC"
            );

        await Assert.That(generated[1]).Contains("FROM \"order_lines\"");
    }

    [Test]
    public async Task ACountAndAnExistenceCountTheRowsAndASingleResultRefusesNone()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;

        scenario.Database.ReturnsRow([("count", 4L)]);
        scenario.Database.ReturnsRow([("count", 0L)]);
        scenario.Database.ReturnsNoRow();
        scenario.Database.ReturnsNoRow();

        await Assert.That(await ledgers.CountOthers(First)).IsEqualTo(4L);
        await Assert.That(await ledgers.AnyOf([First, Second])).IsFalse();
        await Assert.That(await ledgers.Matching(First)).IsNull();

        await Assert
            .That(async () => await ledgers.Single(First))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("LedgerRepository.Single found no row");

        var commands = scenario.Database.Commands;

        await Assert.That(commands[0].Sql).EndsWith(" WHERE \"id\" <> $1");
        await Assert.That(commands[1].Sql).EndsWith(" WHERE \"id\" IN ($1, $2)");
        await Assert.That(commands[1].ParameterText).IsEqualTo($"Guid:{First} | Guid:{Second}");
    }

    /// <summary>
    /// A NULL in a column mapped NOT NULL is broken data: one value fails on it as the list and the
    /// entity query do, and is not taken for no row.
    /// </summary>
    [Test]
    public async Task ANullInANotNullColumnFailsOneValueAsItFailsTheListAndTheEntity()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;

        scenario.Database.ReturnsRow([("id", null)]);
        scenario.Database.ReturnsRow([("name", null)]);
        scenario.Database.ReturnsRow([("id", null)]);
        scenario.Database.ReturnsRow(LedgerScenario.LedgerRow(First, null!));

        await Assert
            .That(async () => await ledgers.IdOf(First))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("NULL in column 'id'");

        await Assert
            .That(async () => await ledgers.NameOf(First))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("NULL in column 'name'");

        await Assert
            .That(async () => await ledgers.IdsOf(First))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("NULL in column 'id'");

        await Assert
            .That(async () => await ledgers.Matching(First))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is NULL");
    }

    [Test]
    public async Task OneValueIsTheValueAndRefusesNoRowAndTwo()
    {
        var scenario = LedgerScenario.Open();
        await using var session = scenario.Factory.OpenSession();
        var ledgers = new LedgerBook(session).Ledgers;

        scenario.Database.ReturnsRow([("id", Second)]);
        scenario.Database.ReturnsNoRow();
        scenario.Database.ReturnsNoRow();

        scenario.Database.ReturnsRows(
            [("id", First)],
            [
                [Second],
            ]
        );

        scenario.Database.ReturnsRows(
            [("name", "a")],
            [
                ["b"],
            ]
        );

        await Assert.That(await ledgers.IdOf(First)).IsEqualTo(Second);

        await Assert
            .That(async () => await ledgers.IdOf(First))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("LedgerRepository.IdOf found no row");

        await Assert
            .That(async () => await ledgers.NameOf(First))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("LedgerRepository.NameOf found no row");

        await Assert.That(async () => await ledgers.IdOf(First)).Throws<NonUniqueResultException>();

        await Assert
            .That(async () => await ledgers.NameOf(First))
            .Throws<NonUniqueResultException>();
    }

    [Test]
    public async Task ATenantSessionFiltersAQueryWrittenAsTextByItsTenant()
    {
        var scenario = LedgerScenario.OpenTenant();
        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Buyer));

        scenario.Database.ReturnsNoRow();

        await new LedgerBook(session).TenantLedgers.Others(First);

        var command = scenario.Database.Commands.Single();

        await Assert.That(command.Sql).Contains("\"tenant_id\" = $");
        await Assert.That(command.ParameterText).Contains($"Guid:{Buyer}");
        await Assert.That(command.ParameterText).Contains($"Guid:{First}");
    }

    [Test]
    [NotInParallel]
    public async Task AGeneratedQueryAllocatesNoMoreThanTheCriteriaWrittenByHand()
    {
        var ids = new[] { OrderId.From(First), OrderId.From(Second) };

        var generated = await Allocated(context => context.Orders.InStatus(ids, OrderStatus.Draft));

        var written = await Allocated(context =>
            context
                .Session.Query<Order>()
                .Where(
                    Restrictions.And(
                        OrderColumns.Id.In(ids),
                        OrderColumns.Status.Eq(OrderStatus.Draft)
                    )
                )
                .OrderBy(OrderColumns.Number)
                .OrderBy(OrderColumns.Id.Desc())
                .ListAsync()
        );

        await Assert.That(generated).IsLessThanOrEqualTo(written);
    }

    /// <summary>The least bytes one call allocates on this thread, over several calls after a warm-up.</summary>
    private static async Task<long> Allocated(Func<OrderingSession, ValueTask<IList<Order>>> call)
    {
        const int Warmup = 50;
        const int Measured = 50;

        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var context = new OrderingSession(session);
        var least = long.MaxValue;

        for (var i = 0; i < Warmup + Measured; i++)
        {
            scenario.Database.ReturnsNoRow();

            var before = GC.GetAllocatedBytesForCurrentThread();
            var pending = call(context);

            // The fake database answers at once, so the whole call ran on this thread.
            var bytes = GC.GetAllocatedBytesForCurrentThread() - before;

            await pending;

            if (i >= Warmup)
            {
                least = Math.Min(least, bytes);
            }
        }

        return least;
    }

    /// <summary>The statements of a call whose database answers with two orders and no line.</summary>
    private static async Task<List<string>> Fetched(
        Func<OrderingSession, ValueTask<IList<Order>>> call
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRows(
            OrderRows.Columns(First, "draft", null, null),
            [
                [.. OrderRows.Columns(Second, "draft", null, null).Select(column => column.Value)],
            ]
        );

        scenario.Database.ReturnsNoOrderLines();

        var orders = await call(new OrderingSession(session));

        await Assert.That(orders.Count).IsEqualTo(2);
        await Assert.That(orders.All(order => LazyCollections.IsInitialized(order.Lines))).IsTrue();

        return
        [
            .. scenario.Database.Commands.Select(command =>
                $"{command.Sql} | {command.ParameterText}"
            ),
        ];
    }

    private static async Task<(string Sql, string Parameters)> Sent<TResult>(
        Func<OrderingSession, ValueTask<TResult>> call
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow();
        await call(new OrderingSession(session));

        var command = scenario.Database.Commands.Single();

        return (command.Sql, command.ParameterText);
    }
}
