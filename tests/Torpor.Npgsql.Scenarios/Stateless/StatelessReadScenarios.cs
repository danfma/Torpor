using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Orders;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.NativeSql.Projections;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Stateless;

/// <summary>
/// Stateless reads against a real PostgreSQL (ADR-0033, Decisions 3 and 5): <c>Get</c> and
/// <c>Refresh</c> (including <c>xmin</c> and counter versions, unloaded references, keeping or
/// resetting loaded references by foreign-key change, and detached collections), <c>Query</c>
/// (including <c>SetReadOnly</c> no-op) and <c>CreateSQLQuery</c> (entity hydration, scalars, DTO
/// projections, and join duplicate rows in <c>List</c> vs <c>UniqueResult</c>), keyset-paged updates
/// with <c>UpdateMultiple</c>, batched reference <c>Fetch</c> for one and several keys, and reads
/// after a rollback. A suite inherits these scenarios with <c>[InheritsTests]</c> and supplies the
/// database, so they run under JIT and Native AOT.
/// </summary>
public abstract class StatelessReadScenarios(ScenarioDatabase database)
{
    private static readonly ResultTransformer<OrderSummary> Summaries =
        Transformers.AliasToBean<OrderSummary>();

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetAndRefreshHydrateFreshUntrackedInstancesAndReloadDatabaseChanges(
        SessionApi api
    )
    {
        var customer = new Customer(CustomerId.From(Guid.NewGuid()), "Ana Initial");
        var order = NewOrder($"STATELESS-GET-{Guid.NewGuid():N}", 99.9m, "initial notes");

        order.PlaceFor(customer);
        order.AddLine(new OrderLine(Guid.NewGuid(), "widget", 2));

        await using (var seeder = NpgsqlScenario.Open(database))
        await using (var seed = seeder.Factory.OpenSession())
        {
            seed.Add(customer);
            seed.Add(order);
            await seed.Flush(api);
        }

        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenStatelessSession();

        var first = await session.Get<Order, OrderId>(api, order.Id);
        var second = await session.Get<Order, OrderId>(api, order.Id);

        await Assert.That(first).IsNotNull();
        await Assert.That(second).IsNotNull();
        await Assert.That(first).IsNotSameReferenceAs(second);
        await Assert.That(first!.Id).IsEqualTo(order.Id);
        await Assert.That(first.Number).IsEqualTo(order.Number);
        await Assert.That(first.Status).IsEqualTo(OrderStatus.Draft);
        await Assert.That(first.Notes).IsEqualTo("initial notes");
        await Assert.That(first.Total).IsEqualTo(Money.From(99.9m, CurrencyCode.From("BRL")));
        await Assert.That(first.Version).IsEqualTo(0);

        // Many-to-one reference stays unloaded with only its key; zero customer query was sent.
        await Assert.That(first.Customer.HasValue).IsTrue();
        await Assert.That(first.Customer.IsLoaded).IsFalse();
        await Assert.That(first.Customer.Key).IsEqualTo(customer.Id);

        // Collection field holds a detached bag whose read or Add throws LazyInitializationException.
        var lazyRead = await Assert
            .That(() => first.Lines.Count())
            .Throws<LazyInitializationException>();

        await Assert.That(lazyRead!.Message).Contains("stateless session");
        await Assert.That(scenario.Statements).DoesNotContain("customers");
        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(Guid.NewGuid())))
            .IsNull();

        var loadedCustomer = await session.Get<Customer, CustomerId>(api, customer.Id);

        await Assert.That(loadedCustomer).IsNotNull();
        await Assert.That(loadedCustomer!.Name).IsEqualTo("Ana Initial");

        var initialXmin = loadedCustomer.RowVersion;

        await Assert.That(initialXmin).IsNotEqualTo(0u);

        // External updates happen behind the stateless session's back.
        await ExecuteAsync(
            "UPDATE orders SET notes = $1, version = version + 1 WHERE id = $2",
            "updated notes",
            order.Id.Value
        );

        await ExecuteAsync(
            "UPDATE customers SET name = $1 WHERE id = $2",
            "Ana Updated",
            customer.Id.Value
        );

        await session.Refresh(api, first);

        await Assert.That(first.Notes).IsEqualTo("updated notes");
        await Assert.That(first.Version).IsEqualTo(1);
        await Assert.That(second!.Notes).IsEqualTo("initial notes");
        await Assert.That(second.Version).IsEqualTo(0);

        await session.Refresh(api, loadedCustomer);

        await Assert.That(loadedCustomer.Name).IsEqualTo("Ana Updated");
        await Assert.That(loadedCustomer.RowVersion).IsNotEqualTo(initialXmin);

        // Refresh of a deleted row fails without corrupting the instance or faulting the session.
        await ExecuteAsync("DELETE FROM order_lines WHERE order_id = $1", order.Id.Value);
        await scenario.Orders.DeleteAsync(order.Id.Value);

        await Assert
            .That(async () => await session.Refresh(api, first))
            .Throws<ObjectNotFoundException>()
            .WithMessageContaining("cannot be refreshed");

        await Assert.That(first.Notes).IsEqualTo("updated notes");
        await Assert.That(first.Version).IsEqualTo(1);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task QueryAndCreateSqlQueryFilterOrderCountAndProjectUntrackedRows(SessionApi api)
    {
        var prefix = $"SQL-QUERY-{Guid.NewGuid():N}";
        var seeded = new[]
        {
            NewOrder($"{prefix}-1", 10m, "alpha"),
            NewOrder($"{prefix}-2", 20m, "beta"),
            NewOrder($"{prefix}-3", 30m, null),
        };
        var ids = seeded.Select(order => order.Id).ToArray();

        await using (var seeder = NpgsqlScenario.Open(database))
        await using (var seed = seeder.Factory.OpenSession())
        {
            foreach (var order in seeded)
            {
                seed.Add(order);
            }

            await seed.Flush(api);
        }

        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenStatelessSession();

        var ordered = session
            .Query<Order>()
            .Where(OrderColumns.Id.In(ids))
            .OrderBy(OrderColumns.TotalAmount);

        var listed = await List(ordered, api);

        await Assert.That(listed.Select(order => order.Id).SequenceEqual(ids)).IsTrue();
        await Assert.That(listed[0].Notes).IsEqualTo("alpha");
        await Assert.That(listed[1].Notes).IsEqualTo("beta");
        await Assert.That(listed[2].Notes).IsNull();

        await Assert.That(await Count(ordered, api)).IsEqualTo(3L);

        var page = await List(ordered.Skip(1).Take(2), api);

        await Assert.That(page.Select(order => order.Id).SequenceEqual(ids.Skip(1))).IsTrue();

        var readOnlyAlias = await List(ordered.SetReadOnly(true), api);

        await Assert.That(readOnlyAlias.Select(order => order.Id).SequenceEqual(ids)).IsTrue();

        var single = await UniqueResult(
            session.Query<Order>().Where(OrderColumns.Id.Eq(ids[1])),
            api
        );

        await Assert.That(single).IsNotNull();
        await Assert.That(single!.Id).IsEqualTo(ids[1]);
        await Assert.That(single).IsNotSameReferenceAs(listed[1]);

        await Assert
            .That(
                await UniqueResult(
                    session.Query<Order>().Where(OrderColumns.Id.Eq(OrderId.From(Guid.NewGuid()))),
                    api
                )
            )
            .IsNull();

        await Assert
            .That(async () => await UniqueResult(ordered, api))
            .Throws<NonUniqueResultException>();

        // Native SQL entity list returns fresh instances in SQL order.
        var (id0, id1, id2) = (ids[0].Value, ids[1].Value, ids[2].Value);

        var nativeList = await session
            .CreateSQLQuery(
                $"SELECT * FROM orders WHERE id IN ({id0}, {id1}, {id2}) ORDER BY total_amount"
            )
            .AddEntity<Order>()
            .List(api);

        await Assert.That(nativeList.Select(order => order.Id).SequenceEqual(ids)).IsTrue();
        await Assert.That(nativeList[0]).IsNotSameReferenceAs(listed[0]);

        var nativeSingle = await session
            .CreateSQLQuery($"SELECT * FROM orders WHERE id = {id1}")
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert.That(nativeSingle!.Id).IsEqualTo(ids[1]);

        var nativeMissing = await session
            .CreateSQLQuery($"SELECT * FROM orders WHERE id = {Guid.NewGuid()}")
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert.That(nativeMissing).IsNull();

        var scalarCount = await session
            .CreateSQLQuery($"SELECT count(*) FROM orders WHERE id IN ({id0}, {id1}, {id2})")
            .UniqueResult<long>(api);

        await Assert.That(scalarCount).IsEqualTo(3L);

        var summaries = await session
            .CreateSQLQuery(
                $"SELECT id, number, status, notes, placed_at, total_amount FROM orders WHERE id IN ({id0}, {id1}, {id2}) ORDER BY total_amount"
            )
            .SetResultTransformer(Summaries)
            .List(api);

        await Assert
            .That(summaries.Select(summary => summary.Id).SequenceEqual([id0, id1, id2]))
            .IsTrue();
        await Assert.That(summaries[0].Notes).IsEqualTo("alpha");
        await Assert.That(summaries[2].TotalAmount).IsEqualTo(30m);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultOverAJoinThatRepeatsTheEntityReturnsTheFirstInstanceWhileListReturnsDistinctOnes(
        SessionApi api
    )
    {
        var prefix = $"JOIN-{Guid.NewGuid():N}";
        var first = NewOrder($"{prefix}-1", 10m, "with three lines");
        var second = NewOrder($"{prefix}-2", 20m, "with one line");

        first.AddLine(new OrderLine(Guid.NewGuid(), "line-a", 1));
        first.AddLine(new OrderLine(Guid.NewGuid(), "line-b", 2));
        first.AddLine(new OrderLine(Guid.NewGuid(), "line-c", 3));
        second.AddLine(new OrderLine(Guid.NewGuid(), "other-line", 1));

        await using (var seeder = NpgsqlScenario.Open(database))
        await using (var seed = seeder.Factory.OpenSession())
        {
            seed.Add(first);
            seed.Add(second);
            await seed.Flush(api);
        }

        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenStatelessSession();

        // With no session cache, List() hydrates a fresh instance per row, while UniqueResult()
        // checks identifiers and returns the first row's instance. Projecting l.description AS notes
        // distinguishes the three joined rows so assertions verify order and identity directly.
        var rows = await session
            .CreateSQLQuery(
                $"SELECT o.id, o.number, o.status, l.description AS notes, o.placed_at, o.version, o.total_amount, o.total_currency, o.customer_id FROM orders o JOIN order_lines l ON l.order_id = o.id WHERE o.id = {first.Id.Value} ORDER BY l.description"
            )
            .AddEntity<Order>()
            .List(api);

        await Assert.That(rows.Count).IsEqualTo(3);
        await Assert.That(rows.All(row => row.Id == first.Id)).IsTrue();
        await Assert
            .That(rows.Select(row => row.Notes).SequenceEqual(["line-a", "line-b", "line-c"]))
            .IsTrue();
        await Assert.That(rows[0]).IsNotSameReferenceAs(rows[1]);
        await Assert.That(rows[1]).IsNotSameReferenceAs(rows[2]);
        await Assert.That(rows[0]).IsNotSameReferenceAs(rows[2]);

        var unique = await session
            .CreateSQLQuery(
                $"SELECT o.id, o.number, o.status, l.description AS notes, o.placed_at, o.version, o.total_amount, o.total_currency, o.customer_id FROM orders o JOIN order_lines l ON l.order_id = o.id WHERE o.id = {first.Id.Value} ORDER BY l.description"
            )
            .AddEntity<Order>()
            .UniqueResult(api);

        await Assert.That(unique).IsNotNull();
        await Assert.That(unique!.Id).IsEqualTo(first.Id);
        await Assert.That(unique.Notes).IsEqualTo("line-a");

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery(
                        $"SELECT o.* FROM orders o JOIN order_lines l ON l.order_id = o.id WHERE o.id IN ({first.Id.Value}, {second.Id.Value}) ORDER BY o.total_amount, l.description"
                    )
                    .AddEntity<Order>()
                    .UniqueResult(api)
            )
            .Throws<NonUniqueResultException>();

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task KeysetPagedReadAndUpdateMultipleUpdatesEveryRowAcrossPages(SessionApi api)
    {
        var prefix = $"KEYSET-{Guid.NewGuid():N}";
        var orders = Enumerable
            .Range(0, 7)
            .Select(index => NewOrder($"{prefix}-{index:D2}", (index + 1) * 10m, "pending"))
            .ToArray();
        var ids = orders.Select(order => order.Id).ToArray();

        await using (var seeder = NpgsqlScenario.Open(database))
        await using (var seed = seeder.Factory.OpenSession())
        {
            foreach (var order in orders)
            {
                seed.Add(order);
            }

            await seed.Flush(api);
        }

        const int pageSize = 3;
        var pageSizes = new List<int>();
        var visited = new List<OrderId>();
        var cursor = default(OrderNumber?);

        await using var scenario = NpgsqlScenario.Open(database);

        await using (var session = scenario.Factory.OpenStatelessSession())
        {
            while (true)
            {
                var page = await List(
                    NextPageQuery(session, ids, cursor).OrderBy(OrderColumns.Number).Take(pageSize),
                    api
                );

                if (page.Count == 0)
                {
                    break;
                }

                pageSizes.Add(page.Count);
                visited.AddRange(page.Select(order => order.Id));

                foreach (var order in page)
                {
                    order.Annotate($"processed-{order.Number.Value}");
                }

                await session.UpdateMultiple(api, page);

                cursor = page[^1].Number;
            }

            await Assert.That(session.State).IsEqualTo(SessionState.Open);
        }

        await Assert.That(pageSizes.SequenceEqual([3, 3, 1])).IsTrue();
        await Assert.That(visited.SequenceEqual(ids)).IsTrue();

        foreach (var order in orders)
        {
            var stored = (await scenario.Orders.FindAsync(order.Id.Value))!;

            await Assert.That(stored.Notes).IsEqualTo($"processed-{order.Number.Value}");
            await Assert.That(stored.Version).IsEqualTo(1);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task FetchLoadsOneReferenceKeyAndSeveralReferenceKeysWithoutNPlusOne(
        SessionApi api
    )
    {
        var prefix = $"FETCH-{Guid.NewGuid():N}";
        var c1 = new Customer(CustomerId.From(Guid.NewGuid()), "Customer One");
        var c2 = new Customer(CustomerId.From(Guid.NewGuid()), "Customer Two");
        var c3 = new Customer(CustomerId.From(Guid.NewGuid()), "Customer Three");

        var o0 = NewOrder($"{prefix}-0", 10m, "c1-a");
        var o1 = NewOrder($"{prefix}-1", 20m, "c1-b");
        var o2 = NewOrder($"{prefix}-2", 30m, "no-customer");
        var o3 = NewOrder($"{prefix}-3", 40m, "c2");
        var o4 = NewOrder($"{prefix}-4", 50m, "c3");

        o0.PlaceFor(c1);
        o1.PlaceFor(c1);
        o3.PlaceFor(c2);
        o4.PlaceFor(c3);

        await using (var seeder = NpgsqlScenario.Open(database))
        await using (var seed = seeder.Factory.OpenSession())
        {
            seed.Add(c1);
            seed.Add(c2);
            seed.Add(c3);
            seed.Add(o0);
            seed.Add(o1);
            seed.Add(o2);
            seed.Add(o3);
            seed.Add(o4);
            await seed.Flush(api);
        }

        // One distinct customer key shared across two orders plus a null reference.
        var loadedFromFirstCall = await FetchSharedCustomerFromSubsetAsync(
            o0.Id,
            o1.Id,
            o2.Id,
            c1.Id,
            api
        );

        // Several distinct customer keys fetched together in one batched round trip.
        await using var manyKeysScenario = NpgsqlScenario.Open(database);
        await using var session2 = manyKeysScenario.Factory.OpenStatelessSession();

        var all = await List(
            session2
                .Query<Order>()
                .Where(OrderColumns.Id.In(o0.Id, o1.Id, o3.Id, o4.Id))
                .OrderBy(OrderColumns.Number)
                .Fetch(OrderAssociations.Customer),
            api
        );

        await Assert
            .That(all.Select(order => order.Id).SequenceEqual([o0.Id, o1.Id, o3.Id, o4.Id]))
            .IsTrue();
        await Assert.That(all.All(order => order.Customer.IsLoaded)).IsTrue();
        await Assert.That(all[0].Customer.Target.Name).IsEqualTo("Customer One");
        await Assert.That(all[2].Customer.Target.Name).IsEqualTo("Customer Two");
        await Assert.That(all[3].Customer.Target.Name).IsEqualTo("Customer Three");
        await Assert.That(all[0].Customer.Target).IsSameReferenceAs(all[1].Customer.Target);
        await Assert.That(all[0].Customer.Target).IsNotSameReferenceAs(loadedFromFirstCall);

        var batchStatements = manyKeysScenario.Statements.Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries
        );

        await Assert.That(batchStatements.Length).IsEqualTo(2);
        await Assert.That(batchStatements[0]).Contains("FROM \"orders\"");
        await Assert.That(batchStatements[1]).Contains("FROM \"customers\"");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadAfterARollbackSeesOnlyCommittedStateAndRestoresStaleInstances(
        SessionApi api
    )
    {
        var orderId = OrderId.From(Guid.NewGuid());
        var customerId = CustomerId.From(Guid.NewGuid());
        var order = new Order(
            orderId,
            OrderNumber.From($"ROLLBACK-{Guid.NewGuid():N}"),
            Money.From(50m, CurrencyCode.From("BRL"))
        );
        var customer = new Customer(customerId, "original customer");

        order.Annotate("original notes");

        await using (var seeder = NpgsqlScenario.Open(database))
        await using (var seed = seeder.Factory.OpenSession())
        {
            seed.Add(customer);
            seed.Add(order);
            await seed.Flush(api);
        }

        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenStatelessSession();

        var trackedOrder = (await session.Get<Order, OrderId>(api, orderId))!;
        var trackedCustomer = (await session.Get<Customer, CustomerId>(api, customerId))!;
        var committedXmin = trackedCustomer.RowVersion;

        var ephemeral = NewOrder($"EPHEMERAL-{Guid.NewGuid():N}", 75m, "never committed");

        var transaction = await session.Begin(api);

        await session.Insert(api, ephemeral);

        trackedOrder.Annotate("uncommitted notes");
        await session.Update(api, trackedOrder);

        trackedCustomer.Rename("uncommitted customer");
        await session.Update(api, trackedCustomer);

        // Inside the transaction, reads see the uncommitted writes.
        var insideOrder = await session.Get<Order, OrderId>(api, orderId);
        var insideCustomer = await session.Get<Customer, CustomerId>(api, customerId);
        var insideEphemeral = await session.Get<Order, OrderId>(api, ephemeral.Id);

        await Assert.That(insideOrder!.Notes).IsEqualTo("uncommitted notes");
        await Assert.That(insideCustomer!.Name).IsEqualTo("uncommitted customer");
        await Assert.That(insideEphemeral).IsNotNull();

        await Rollback(transaction, api);

        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        // After rollback, the database holds only committed rows, while the instances written in the
        // rolled-back transaction still carry the uncommitted versions and must be refreshed.
        await Assert.That(await session.Get<Order, OrderId>(api, ephemeral.Id)).IsNull();
        await Assert
            .That(await Count(session.Query<Order>().Where(OrderColumns.Id.Eq(ephemeral.Id)), api))
            .IsEqualTo(0L);
        await Assert
            .That(async () => await session.Refresh(api, ephemeral))
            .Throws<ObjectNotFoundException>();

        await Assert.That(trackedOrder.Version).IsEqualTo(1);
        await Assert.That(trackedCustomer.RowVersion).IsNotEqualTo(committedXmin);

        await Assert
            .That(async () => await session.Update(api, trackedOrder))
            .Throws<StaleObjectStateException>();
        await Assert
            .That(async () => await session.Update(api, trackedCustomer))
            .Throws<StaleObjectStateException>();

        var committedOrder = await session.Get<Order, OrderId>(api, orderId);
        var committedCustomer = await session.Get<Customer, CustomerId>(api, customerId);

        await Assert.That(committedOrder!.Notes).IsEqualTo("original notes");
        await Assert.That(committedOrder.Version).IsEqualTo(0);
        await Assert.That(committedCustomer!.Name).IsEqualTo("original customer");
        await Assert.That(committedCustomer.RowVersion).IsEqualTo(committedXmin);

        await session.Refresh(api, trackedOrder);
        await session.Refresh(api, trackedCustomer);

        await Assert.That(trackedOrder.Notes).IsEqualTo("original notes");
        await Assert.That(trackedOrder.Version).IsEqualTo(0);
        await Assert.That(trackedCustomer.Name).IsEqualTo("original customer");
        await Assert.That(trackedCustomer.RowVersion).IsEqualTo(committedXmin);

        trackedOrder.Annotate("after rollback");
        trackedCustomer.Rename("after rollback customer");

        await session.Update(api, trackedOrder);
        await session.Update(api, trackedCustomer);

        var reloaded = await session.Get<Order, OrderId>(api, orderId);

        await Assert.That(reloaded!.Notes).IsEqualTo("after rollback");
        await Assert.That(reloaded.Version).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RefreshKeepsLoadedReferenceWhenKeyMatchesAndResetsItWhenKeyChanges(
        SessionApi api
    )
    {
        var customer1 = new Customer(CustomerId.From(Guid.NewGuid()), "Customer One");
        var customer2 = new Customer(CustomerId.From(Guid.NewGuid()), "Customer Two");
        var order = NewOrder($"STATELESS-REF-REFRESH-{Guid.NewGuid():N}", 45m, "initial");

        order.PlaceFor(customer1);

        await using (var seeder = NpgsqlScenario.Open(database))
        await using (var seed = seeder.Factory.OpenSession())
        {
            seed.Add(customer1);
            seed.Add(customer2);
            seed.Add(order);
            await seed.Flush(api);
        }

        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenStatelessSession();

        var loaded = (
            await UniqueResult(
                session
                    .Query<Order>()
                    .Where(OrderColumns.Id.Eq(order.Id))
                    .Fetch(OrderAssociations.Customer),
                api
            )
        )!;

        await Assert.That(loaded.Customer.IsLoaded).IsTrue();

        var originalTarget = loaded.Customer.Target;

        await Assert.That(originalTarget.Id).IsEqualTo(customer1.Id);

        // Same foreign key: Refresh overwrites scalars and preserves the loaded target instance.
        await ExecuteAsync(
            "UPDATE orders SET notes = $1, version = version + 1 WHERE id = $2",
            "same customer",
            order.Id.Value
        );

        await session.Refresh(api, loaded);

        await Assert.That(loaded.Notes).IsEqualTo("same customer");
        await Assert.That(loaded.Version).IsEqualTo(1);
        await Assert.That(loaded.Customer.IsLoaded).IsTrue();
        await Assert.That(loaded.Customer.Target).IsSameReferenceAs(originalTarget);

        // Foreign key changed: Refresh replaces the reference with Unloaded(newKey).
        await ExecuteAsync(
            "UPDATE orders SET customer_id = $1, version = version + 1 WHERE id = $2",
            customer2.Id.Value,
            order.Id.Value
        );

        await session.Refresh(api, loaded);

        await Assert.That(loaded.Version).IsEqualTo(2);
        await Assert.That(loaded.Customer.IsLoaded).IsFalse();
        await Assert.That(loaded.Customer.HasValue).IsTrue();
        await Assert.That(loaded.Customer.Key).IsEqualTo(customer2.Id);

        // Fetch customer2 so the reference is loaded again, then clear customer_id to NULL.
        var reFetched = (
            await UniqueResult(
                session
                    .Query<Order>()
                    .Where(OrderColumns.Id.Eq(order.Id))
                    .Fetch(OrderAssociations.Customer),
                api
            )
        )!;

        await Assert.That(reFetched.Customer.IsLoaded).IsTrue();
        await Assert.That(reFetched.Customer.Target.Id).IsEqualTo(customer2.Id);

        await ExecuteAsync(
            "UPDATE orders SET customer_id = NULL, version = version + 1 WHERE id = $1",
            order.Id.Value
        );

        await session.Refresh(api, reFetched);

        await Assert.That(reFetched.Version).IsEqualTo(3);
        await Assert.That(reFetched.Customer.IsLoaded).IsFalse();
        await Assert.That(reFetched.Customer.HasValue).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SetReadOnlyIsANoOpOnCriteriaAndNativeSqlAndReturnedEntitiesCanBeUpdated(
        SessionApi api
    )
    {
        var order = NewOrder($"STATELESS-RO-{Guid.NewGuid():N}", 25m, "initial");

        await using (var seeder = NpgsqlScenario.Open(database))
        await using (var seed = seeder.Factory.OpenSession())
        {
            seed.Add(order);
            await seed.Flush(api);
        }

        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenStatelessSession();

        var fromCriteriaReadOnly = (
            await List(
                session.Query<Order>().Where(OrderColumns.Id.Eq(order.Id)).SetReadOnly(true),
                api
            )
        )[0];

        var fromCriteriaWritable = (
            await List(
                session.Query<Order>().Where(OrderColumns.Id.Eq(order.Id)).SetReadOnly(false),
                api
            )
        )[0];

        var fromNativeReadOnly = (
            await session
                .CreateSQLQuery($"SELECT * FROM orders WHERE id = {order.Id.Value}")
                .SetReadOnly(true)
                .AddEntity<Order>()
                .List(api)
        )[0];

        var fromNativeWritable = (
            await session
                .CreateSQLQuery($"SELECT * FROM orders WHERE id = {order.Id.Value}")
                .SetReadOnly(false)
                .AddEntity<Order>()
                .List(api)
        )[0];

        await Assert.That(fromCriteriaReadOnly).IsNotSameReferenceAs(fromCriteriaWritable);
        await Assert.That(fromNativeReadOnly).IsNotSameReferenceAs(fromCriteriaWritable);
        await Assert.That(fromNativeReadOnly).IsNotSameReferenceAs(fromNativeWritable);

        fromCriteriaReadOnly.Annotate("updated after SetReadOnly");
        await session.Update(api, fromCriteriaReadOnly);

        var reloaded = (await session.Get<Order, OrderId>(api, order.Id))!;

        await Assert.That(reloaded.Notes).IsEqualTo("updated after SetReadOnly");
        await Assert.That(reloaded.Version).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaFetchLoadsCollectionsReadOnlyForOneAndSeveralOrdersAndSupportsSessionHandoff(
        SessionApi api
    )
    {
        var customer = new Customer(CustomerId.From(Guid.NewGuid()), "Collection Buyer");
        var prefix = $"STATELESS-COL-{Guid.NewGuid():N}";
        var orderA = NewOrder($"{prefix}-0", 30m, "with lines");
        var orderB = NewOrder($"{prefix}-1", 20m, "empty");
        var orderC = NewOrder($"{prefix}-2", 10m, "one line");

        orderA.PlaceFor(customer);
        orderA.AddLine(new OrderLine(Guid.NewGuid(), "line-a1", 2));
        orderA.AddLine(new OrderLine(Guid.NewGuid(), "line-a2", 3));
        orderC.AddLine(new OrderLine(Guid.NewGuid(), "line-c1", 1));

        await using (var seeder = NpgsqlScenario.Open(database))
        await using (var seed = seeder.Factory.OpenSession())
        {
            seed.Add(customer);
            seed.Add(orderA);
            seed.Add(orderB);
            seed.Add(orderC);
            await seed.Flush(api);
        }

        // Single owner uses the scalar select and returns a read-only collection.
        await using (var singleScenario = NpgsqlScenario.Open(database))
        await using (var session = singleScenario.Factory.OpenStatelessSession())
        {
            var single = (
                await UniqueResult(
                    session
                        .Query<Order>()
                        .Where(OrderColumns.Id.Eq(orderA.Id))
                        .Fetch(OrderAssociations.Lines),
                    api
                )
            )!;

            var singleStatements = singleScenario.Statements.Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries
            );

            await Assert.That(singleStatements.Length).IsEqualTo(2);
            await Assert.That(singleStatements[1]).Contains("FROM \"order_lines\"");
            await Assert.That(singleStatements[1]).Contains("WHERE \"order_id\" = $1");
            await Assert.That(singleStatements[1]).DoesNotContain("ANY(");

            var lineList = (IList<OrderLine>)single.Lines;

            await Assert.That(LazyCollections.IsInitialized(single.Lines)).IsTrue();
            await Assert.That(lineList.IsReadOnly).IsTrue();
            await Assert.That(lineList.Count).IsEqualTo(2);
            await Assert
                .That(
                    lineList
                        .Select(line => line.Description)
                        .OrderBy(text => text, StringComparer.Ordinal)
                        .SequenceEqual(["line-a1", "line-a2"])
                )
                .IsTrue();
            await Assert.That(lineList.All(line => line.OrderId == orderA.Id)).IsTrue();

            await AssertOrderLinesReadOnly(lineList, orderA.Id, lineList[0]);

            // Refresh leaves the fetched read-only collection intact.
            await ExecuteAsync(
                "UPDATE orders SET notes = $1, version = version + 1 WHERE id = $2",
                "refreshed notes",
                orderA.Id.Value
            );

            await session.Refresh(api, single);

            await Assert.That(single.Notes).IsEqualTo("refreshed notes");
            await Assert.That(LazyCollections.IsInitialized(single.Lines)).IsTrue();
            await Assert.That(lineList.Count).IsEqualTo(2);
            await AssertOrderLinesReadOnly(lineList, orderA.Id, lineList[0]);

            // Unfetched collection on Get remains uninitialized and refuses reading.
            var unfetched = (await session.Get<Order, OrderId>(api, orderA.Id))!;

            await Assert.That(LazyCollections.IsInitialized(unfetched.Lines)).IsFalse();
            await Assert.That(() => unfetched.Lines.Count()).Throws<LazyInitializationException>();
        }

        // Several owners batch via ANY($1), including an owner with zero lines.
        Order fetchedForDelete;
        await using (var batchScenario = NpgsqlScenario.Open(database))
        await using (var session = batchScenario.Factory.OpenStatelessSession())
        {
            var orders = await List(
                session
                    .Query<Order>()
                    .Where(OrderColumns.Id.In(orderA.Id, orderB.Id, orderC.Id))
                    .OrderBy(OrderColumns.Number)
                    .Fetch(OrderAssociations.Lines),
                api
            );

            var batchStatements = batchScenario.Statements.Split(
                '\n',
                StringSplitOptions.RemoveEmptyEntries
            );

            await Assert.That(batchStatements.Length).IsEqualTo(2);
            await Assert.That(batchStatements[1]).Contains("FROM \"order_lines\"");
            await Assert.That(batchStatements[1]).Contains("= ANY($1)");
            await Assert.That(orders.Count).IsEqualTo(3);
            await Assert.That(orders[0].Lines.Count()).IsEqualTo(2);
            await Assert.That(orders[1].Lines).IsEmpty();
            await Assert.That(LazyCollections.IsInitialized(orders[1].Lines)).IsTrue();
            await Assert.That(((IList<OrderLine>)orders[1].Lines).IsReadOnly).IsTrue();
            await Assert.That(orders[2].Lines.Single().Description).IsEqualTo("line-c1");

            await AssertOrderLinesReadOnly(
                (IList<OrderLine>)orders[1].Lines,
                orderB.Id,
                existing: null
            );

            fetchedForDelete = orders[0];
        }

        // Hand-off to ISession: Initialize is refused and Delete cascades DB children by owner key.
        await using (var trackedScenario = NpgsqlScenario.Open(database))
        await using (var tracked = trackedScenario.Factory.OpenSession())
        {
            await Assert
                .That(() => tracked.Initialize(fetchedForDelete.Lines))
                .Throws<ArgumentException>()
                .WithMessageContaining("belongs to another session");
            await Assert
                .That(() => tracked.Initialize(fetchedForDelete, OrderAssociations.Lines))
                .Throws<ArgumentException>()
                .WithMessageContaining("not tracked");

            tracked.Delete(fetchedForDelete);
            await Assert.That(LazyCollections.IsInitialized(fetchedForDelete.Lines)).IsFalse();
            await tracked.Flush(api);
        }

        await using var verify = NpgsqlScenario.Open(database);

        await Assert.That(await verify.Orders.FindAsync(orderA.Id.Value)).IsNull();

        await using var remainingCmd = database.DataSource.CreateCommand(
            "SELECT count(*) FROM order_lines WHERE order_id = $1"
        );

        remainingCmd.Parameters.Add(new NpgsqlParameter { Value = orderA.Id.Value });
        var remaining = (long)(await remainingCmd.ExecuteScalarAsync())!;

        await Assert.That(remaining).IsEqualTo(0L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UpdateMultipleAcceptsLazySequenceEnumeratedOnce(SessionApi api)
    {
        var prefix = $"LAZY-MANY-{Guid.NewGuid():N}";
        var orders = Enumerable
            .Range(0, 3)
            .Select(index => NewOrder($"{prefix}-{index}", (index + 1) * 10m, "before"))
            .ToArray();

        await using (var seeder = NpgsqlScenario.Open(database))
        await using (var seed = seeder.Factory.OpenSession())
        {
            foreach (var order in orders)
            {
                seed.Add(order);
            }

            await seed.Flush(api);
        }

        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenStatelessSession();

        var loaded = await List(
            session
                .Query<Order>()
                .Where(OrderColumns.Id.In(orders.Select(order => order.Id).ToArray()))
                .OrderBy(OrderColumns.Number),
            api
        );

        var enumerations = 0;

        IEnumerable<Order> LazyUpdated()
        {
            enumerations++;

            foreach (var order in loaded)
            {
                order.Annotate($"after-{order.Number.Value}");

                yield return order;
            }
        }

        await session.UpdateMultiple(api, LazyUpdated());

        await Assert.That(enumerations).IsEqualTo(1);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        foreach (var order in orders)
        {
            var stored = (await scenario.Orders.FindAsync(order.Id.Value))!;

            await Assert.That(stored.Notes).IsEqualTo($"after-{order.Number.Value}");
            await Assert.That(stored.Version).IsEqualTo(1);
        }
    }

    private static async ValueTask AssertOrderLinesReadOnly(
        IList<OrderLine> lines,
        OrderId orderId,
        OrderLine? existing
    )
    {
        var replacement = new OrderLine(Guid.NewGuid(), "extra", 1);
        Action[] mutations =
        [
            () => lines.Add(replacement),
            () => lines.Insert(0, replacement),
            () => lines.Remove(existing ?? replacement),
            () => lines.Remove(replacement),
            () => lines.RemoveAt(0),
            () => lines.Clear(),
            () => lines[0] = replacement,
        ];

        foreach (var mutate in mutations)
        {
            var refusal = await Assert.That(mutate).Throws<InvalidOperationException>();

            await Assert.That(refusal!.Message).Contains(nameof(OrderLine));
            await Assert.That(refusal.Message).Contains("_lines");
            await Assert.That(refusal.Message).Contains(nameof(Order));
            await Assert.That(refusal.Message).Contains(orderId.ToString());
            await Assert
                .That(refusal.Message)
                .Contains("stateless session, which never writes collection changes");
        }
    }

    private async Task<Customer> FetchSharedCustomerFromSubsetAsync(
        OrderId o0,
        OrderId o1,
        OrderId o2,
        CustomerId customerId,
        SessionApi api
    )
    {
        await using var oneKeyScenario = NpgsqlScenario.Open(database);
        await using var session = oneKeyScenario.Factory.OpenStatelessSession();

        var subset = await List(
            session
                .Query<Order>()
                .Where(OrderColumns.Id.In(o0, o1, o2))
                .OrderBy(OrderColumns.Number)
                .Fetch(OrderAssociations.Customer),
            api
        );

        await Assert.That(subset.Select(order => order.Id).SequenceEqual([o0, o1, o2])).IsTrue();
        await Assert.That(subset[0].Customer.IsLoaded).IsTrue();
        await Assert.That(subset[1].Customer.IsLoaded).IsTrue();
        await Assert.That(subset[0].Customer.Target.Id).IsEqualTo(customerId);
        await Assert.That(subset[0].Customer.Target.Name).IsEqualTo("Customer One");
        await Assert.That(subset[0].Customer.Target).IsSameReferenceAs(subset[1].Customer.Target);
        await Assert.That(subset[2].Customer.HasValue).IsFalse();

        var statements = oneKeyScenario.Statements.Split(
            '\n',
            StringSplitOptions.RemoveEmptyEntries
        );

        await Assert.That(statements.Length).IsEqualTo(2);
        await Assert.That(statements[0]).Contains("FROM \"orders\"");
        await Assert.That(statements[1]).Contains("FROM \"customers\"");

        return subset[0].Customer.Target;
    }

    private static ICriteria<Order> NextPageQuery(
        IStatelessSession session,
        OrderId[] ids,
        OrderNumber? after
    )
    {
        var query = session.Query<Order>().Where(OrderColumns.Id.In(ids));

        return after is { } cursor ? query.Where(OrderColumns.Number.Gt(cursor)) : query;
    }

    private static Order NewOrder(string number, decimal amount, string? notes)
    {
        var order = new Order(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From(number),
            Money.From(amount, CurrencyCode.From("BRL"))
        );

        if (notes is not null)
        {
            order.Annotate(notes);
        }

        return order;
    }

    private static async ValueTask<IList<TEntity>> List<TEntity>(
        ICriteria<TEntity> criteria,
        SessionApi api
    )
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

    private static async ValueTask<TEntity?> UniqueResult<TEntity>(
        ICriteria<TEntity> criteria,
        SessionApi api
    )
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.UniqueResult() : await criteria.UniqueResultAsync();

    private static async ValueTask<long> Count<TEntity>(ICriteria<TEntity> criteria, SessionApi api)
        where TEntity : class =>
        api == SessionApi.Sync ? criteria.Count() : await criteria.CountAsync();

    private static async ValueTask Rollback(ISessionTransaction transaction, SessionApi api)
    {
        if (api == SessionApi.Sync)
        {
            transaction.Rollback();
        }
        else
        {
            await transaction.RollbackAsync();
        }
    }

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        }

        await command.ExecuteNonQueryAsync();
    }
}
