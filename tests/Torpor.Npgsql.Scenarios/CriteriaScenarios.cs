using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Orders;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios;

public abstract partial class NpgsqlScenarios
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaOperatorsUseDatabaseNullTextAndConvertedComponentSemantics(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);

        var orders = Enumerable
            .Range(1, 3)
            .Select(i => new Order(
                OrderId.From(Guid.NewGuid()),
                OrderNumber.From($"CRITERIA-{i}"),
                Money.From(i * 10m, CurrencyCode.From("BRL"))
            ))
            .ToArray();

        orders[1].Annotate("fragile");
        orders[2].Annotate("FRAGILE");
        orders[2].Place(DateTimeOffset.UtcNow);

        await using (var seed = scenario.Factory.OpenSession())
        {
            foreach (var order in orders)
            {
                seed.Add(order);
            }

            await seed.Flush(api);
        }

        try
        {
            await using var session = scenario.Factory.OpenSession();

            var root = session
                .Query<Order>()
                .Where(OrderColumns.Id.In(orders.Select(o => o.Id).ToArray()));

            var predicates = (Criterion<Order>[])
                [
                    OrderColumns.TotalAmount.Eq(20m),
                    OrderColumns.TotalAmount.Ne(20m),
                    OrderColumns.TotalAmount.Lt(20m),
                    OrderColumns.TotalAmount.Le(20m),
                    OrderColumns.TotalAmount.Gt(20m),
                    OrderColumns.TotalAmount.Ge(20m),
                    OrderColumns.Notes.IsNull(),
                    OrderColumns.Notes.IsNotNull(),
                    OrderColumns.Notes.Like("%frag%"),
                    OrderColumns.Number.Like("CRITERIA-%"),
                    OrderColumns.Id.In(),
                    OrderColumns.CustomerId.IsNull(),
                    OrderColumns.TotalCurrency.Eq(CurrencyCode.From("BRL")),
                    Restrictions.And(
                        Restrictions.Or(
                            OrderColumns.TotalAmount.Eq(10m),
                            OrderColumns.TotalAmount.Eq(30m)
                        ),
                        Restrictions.Not(OrderColumns.Status.Eq(OrderStatus.Placed))
                    ),
                ];

            var expected = (long[])[1, 2, 1, 2, 1, 2, 1, 2, 1, 3, 0, 3, 3, 1];

            for (var i = 0; i < predicates.Length; i++)
            {
                var query = root.Where(predicates[i]);

                await Assert
                    .That(api == SessionApi.Sync ? query.Count() : await query.CountAsync())
                    .IsEqualTo(expected[i]);
            }

            var page = root.OrderBy(OrderColumns.Notes).OrderBy(OrderColumns.Id).Skip(2);
            var rows = api == SessionApi.Sync ? page.List() : await page.ListAsync();
            await Assert.That(rows.Count).IsEqualTo(1);
            await Assert.That(rows[0].Id).IsEqualTo(orders[0].Id); // PostgreSQL ASC defaults to NULLS LAST.

            await Assert
                .That(scenario.Statements.Contains("FROM \"customers\"", StringComparison.Ordinal))
                .IsFalse();
        }
        finally
        {
            foreach (var order in orders)
            {
                await scenario.Orders.DeleteAsync(order.Id.Value);
            }
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriterionOperatorsSendTheStatementAndParametersOfRestrictions(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var draft = NewOrder(Guid.NewGuid());
        var placed = NewOrder(Guid.NewGuid());
        var annotated = NewOrder(Guid.NewGuid());
        placed.Place(DateTimeOffset.UtcNow);
        annotated.Annotate("fragile");

        await using (var seed = scenario.Factory.OpenSession())
        {
            seed.Add(draft);
            seed.Add(placed);
            seed.Add(annotated);
            await seed.Flush(api);
        }

        try
        {
            var seeded = OrderColumns.Id.In(draft.Id, placed.Id, annotated.Id);
            var isDraft = OrderColumns.Status.Eq(OrderStatus.Draft);
            var isPlaced = OrderColumns.Status.Eq(OrderStatus.Placed);
            var unannotated = OrderColumns.Notes.IsNull();

            var grouped = seeded && (isPlaced || !unannotated) && (isDraft || isPlaced);
            var mixedPrecedence = seeded && (isPlaced || !unannotated) & (isDraft | isPlaced);

            var placedOrAnnotated = Restrictions.Or(isPlaced, Restrictions.Not(unannotated));
            var draftOrPlaced = Restrictions.Or(isDraft, isPlaced);

            var forms = new[]
            {
                (
                    Operators: grouped,
                    Restrictions: Restrictions.And(
                        Restrictions.And(seeded, placedOrAnnotated),
                        draftOrPlaced
                    )
                ),
                (
                    Operators: mixedPrecedence,
                    Restrictions: Restrictions.And(
                        seeded,
                        Restrictions.And(placedOrAnnotated, draftOrPlaced)
                    )
                ),
            };

            await using var session = scenario.Factory.OpenSession();
            await using var stateless = scenario.Factory.OpenStatelessSession();

            foreach (var root in new[] { session.Query<Order>(), stateless.Query<Order>() })
            {
                foreach (var form in forms)
                {
                    var expected = await Sent(scenario, root.Where(form.Restrictions), api);
                    var actual = await Sent(scenario, root.Where(form.Operators), api);

                    await Assert.That(actual.Statement).IsNotEmpty();
                    await Assert.That(actual.Parameters).IsNotEmpty();
                    await Assert.That(actual.Statement).IsEqualTo(expected.Statement);
                    await Assert.That(actual.Parameters).IsEqualTo(expected.Parameters);
                    await Assert.That(actual.Ids).IsEqualTo(expected.Ids);

                    await Assert
                        .That(actual.Ids)
                        .IsEqualTo(
                            string.Join(",", new[] { placed.Id.Value, annotated.Id.Value }.Order())
                        );
                }
            }
        }
        finally
        {
            await scenario.Orders.DeleteAsync(draft.Id.Value);
            await scenario.Orders.DeleteAsync(placed.Id.Value);
            await scenario.Orders.DeleteAsync(annotated.Id.Value);
        }
    }

    /// <summary>Lists the orders and returns what that one query sent and read.</summary>
    private static async Task<(string Statement, string Parameters, string Ids)> Sent(
        NpgsqlScenario scenario,
        ICriteria<Order> query,
        SessionApi api
    )
    {
        var statements = scenario.Statements.Length;
        var parameters = scenario.Binder.Parameters.Count;
        var rows = api == SessionApi.Sync ? query.List() : await query.ListAsync();

        return (
            scenario.Statements[statements..].Trim(),
            string.Join(
                " | ",
                scenario
                    .Binder.Parameters.Skip(parameters)
                    .Select(parameter =>
                        parameter.Value is Array array
                            ? string.Join(",", array.Cast<object>())
                            : $"{parameter.Value}"
                    )
            ),
            string.Join(",", rows.Select(order => order.Id.Value).Order())
        );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaTakeZeroAndCountFlushMembershipOnlyCascades(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var order = NewOrder(Guid.NewGuid());
        await using var session = scenario.Factory.OpenSession();
        session.Add(order);
        await session.Flush(api);
        var first = new OrderLine(Guid.NewGuid(), "first", 1);
        first.PlaceIn(order);
        order.AddLine(first);
        var root = session.Query<OrderLine>().Where(OrderLineColumns.OrderId.Eq(order.Id));

        await Assert
            .That(
                api == SessionApi.Sync
                    ? root.Take(0).List().Count
                    : (await root.Take(0).ListAsync()).Count
            )
            .IsEqualTo(0);

        await Assert
            .That(api == SessionApi.Sync ? root.Count() : await root.CountAsync())
            .IsEqualTo(1L);

        var second = new OrderLine(Guid.NewGuid(), "second", 1);
        second.PlaceIn(order);
        order.AddLine(second);

        await Assert
            .That(api == SessionApi.Sync ? root.Count() : await root.CountAsync())
            .IsEqualTo(2L);

        session.Delete(order);
        await session.Flush(api);
    }

    [Test]
    public Task RepeatedWhereKeepsEveryTerm() => RepeatedWhere(SessionApi.Sync);

    [Test]
    public Task RepeatedWhereKeepsEveryTermAsync() => RepeatedWhere(SessionApi.Async);

    private async Task RepeatedWhere(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var a = NewOrder(Guid.NewGuid());
        var b = NewOrder(Guid.NewGuid());
        b.Place(DateTimeOffset.UtcNow);
        var c = new Order(OrderId.From(Guid.NewGuid()), OrderNumber.From("2026-OTHER"), a.Total);

        await using (var seed = scenario.Factory.OpenSession())
        {
            seed.Add(a);
            seed.Add(b);
            seed.Add(c);
            await seed.Flush(api);
        }

        try
        {
            await using var session = scenario.Factory.OpenSession();

            var query = session
                .Query<Order>()
                .Where(
                    Restrictions.And(
                        OrderColumns.Id.In(a.Id, b.Id, c.Id),
                        OrderColumns.Status.Eq(OrderStatus.Draft)
                    )
                )
                .Where(OrderColumns.Number.Eq(a.Number));

            var rows = api == SessionApi.Sync ? query.List() : await query.ListAsync();

            await Assert
                .That(string.Join(",", rows.Select(order => order.Id.Value)))
                .IsEqualTo(a.Id.Value.ToString());
        }
        finally
        {
            await scenario.Orders.DeleteAsync(a.Id.Value);
            await scenario.Orders.DeleteAsync(b.Id.Value);
            await scenario.Orders.DeleteAsync(c.Id.Value);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaPagesCountAndReusePreserveIdentityAndLazyBags(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);

        var orders = new[]
        {
            NewOrder(Guid.NewGuid()),
            NewOrder(Guid.NewGuid()),
            NewOrder(Guid.NewGuid()),
        };

        await using (var seed = scenario.Factory.OpenSession())
        {
            foreach (var order in orders)
            {
                seed.Add(order);
            }

            await seed.Flush(api);
        }

        try
        {
            await using var session = scenario.Factory.OpenSession();

            var root = session
                .Query<Order>()
                .Where(OrderColumns.Id.In(orders.Select(o => o.Id).ToArray()));

            var page = root.OrderBy(OrderColumns.Number).OrderBy(OrderColumns.Id.Desc()).Take(2);
            var first = api == SessionApi.Sync ? page.List() : await page.ListAsync();

            var second =
                api == SessionApi.Sync ? page.Skip(2).List() : await page.Skip(2).ListAsync();

            var total =
                api == SessionApi.Sync ? page.Take(0).Count() : await page.Take(0).CountAsync();

            await Assert.That(total).IsEqualTo(3L);
            await Assert.That(first.Count).IsEqualTo(2);
            await Assert.That(second.Count).IsEqualTo(1);
            await Assert.That(first.Any(o => o.Id == second[0].Id)).IsFalse();

            await Assert
                .That(await session.Get<Order, OrderId>(api, first[0].Id))
                .IsSameReferenceAs(first[0]);

            await Assert
                .That(
                    scenario.Statements.Contains("FROM \"order_lines\"", StringComparison.Ordinal)
                )
                .IsFalse();

            await session.InitializeAsync(first[0].Lines);
            await Assert.That(first[0].Lines.Any()).IsFalse();

            await Assert
                .That(
                    api == SessionApi.Sync
                        ? root.Take(0).List().Count
                        : (await root.Take(0).ListAsync()).Count
                )
                .IsEqualTo(0);
        }
        finally
        {
            foreach (var order in orders)
            {
                await scenario.Orders.DeleteAsync(order.Id.Value);
            }
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaAutoFlushesAndManualKeepsRemovedIdentity(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var order = NewOrder(Guid.NewGuid());
        await using var session = scenario.Factory.OpenSession();
        session.Add(order);
        var query = session.Query<Order>().Where(OrderColumns.Id.Eq(order.Id));
        var total = api == SessionApi.Sync ? query.Count() : await query.CountAsync();
        await Assert.That(total).IsEqualTo(1L);
        session.FlushMode = FlushMode.Manual;
        session.Delete(order);
        await Assert.That(await session.Get<Order, OrderId>(api, order.Id)).IsNull();

        await Assert
            .That(api == SessionApi.Sync ? query.UniqueResult() : await query.UniqueResultAsync())
            .IsSameReferenceAs(order);

        session.FlushMode = FlushMode.Auto;

        await Assert
            .That(api == SessionApi.Sync ? query.Count() : await query.CountAsync())
            .IsEqualTo(0L);
    }
}
