using System;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// <c>Order.Customer</c>, a nullable many-to-one reference (ADR-0008), over the fake database: loading
/// through the identity map and by key, the foreign key as the only dirty state, flush ordering and the
/// failures of a lazy load.
/// </summary>
public sealed class ManyToOneTests
{
    private const string SelectCustomer =
        "SELECT \"id\", \"name\", \"xmin\" FROM \"customers\" WHERE \"id\" = $1";

    private const string InsertCustomer =
        "INSERT INTO \"customers\" (\"id\", \"name\") VALUES ($1, $2) RETURNING \"xmin\"";

    private const string SetCustomer =
        "UPDATE \"orders\" SET \"customer_id\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4";

    private static readonly Guid OrderGuid = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid CustomerGuid = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid OtherGuid = Guid.Parse("8f9619ff-8b86-d011-b42d-00c04fc964ff");

    private static readonly OrderId Id = OrderId.From(OrderGuid);

    [Test]
    public async Task LazyLoadOfATrackedCustomerHitsTheIdentityMapAndSendsNoSql()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(CustomerRow(CustomerGuid));
        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );

        await using var session = scenario.Factory.OpenSession();
        var tracked = session.Get<Customer, CustomerId>(CustomerId.From(CustomerGuid));
        var order = session.Get<Order, OrderId>(Id)!;

        await Assert.That(ReferenceEquals(order.Customer, tracked)).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task LazyLoadOfAnUntrackedCustomerRunsOneGetByIdAndTracksIt()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );
        scenario.Database.ReturnsRow(CustomerRow(CustomerGuid));

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(Id)!;

        var customer = order.Customer;

        await Assert.That(customer!.Name).IsEqualTo("Ana");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectCustomer);
        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid:{CustomerGuid}");

        // Cached in the reference, and tracked by the session: neither asks the database again.
        await Assert.That(ReferenceEquals(order.Customer, customer)).IsTrue();
        await Assert
            .That(
                ReferenceEquals(
                    session.Get<Customer, CustomerId>(CustomerId.From(CustomerGuid)),
                    customer
                )
            )
            .IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task TheForeignKeyIsReadableWithoutAnyQuery()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(Id)!;

        await Assert.That(order.CustomerId).IsEqualTo(CustomerId.From(CustomerGuid));
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ANullForeignKeyOnANullableReferenceIsAnEmptyReference()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(OrderGuid, "draft", null, null));

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(Id)!;

        await Assert.That(order.CustomerId).IsNull();
        await Assert.That(order.Customer).IsNull();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SettingAnInstanceMarksOnlyTheKeyDirtyAndSendsOneUpdate(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(OrderGuid, "draft", null, null));

        await using var session = scenario.Factory.OpenSession();
        var order = (await session.Get<Order, OrderId>(api, Id))!;

        order.PlaceFor(new Customer(CustomerId.From(OtherGuid), "Bia"));
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SetCustomer);
        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid:{OtherGuid} | Int32:4 | Guid:{OrderGuid} | Int32:3");
    }

    [Test]
    public async Task ClearingTheReferenceWritesNull()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(Id)!;

        order.ClearCustomer();
        session.Flush();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SetCustomer);
        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid:NULL | Int32:4 | Guid:{OrderGuid} | Int32:3");
    }

    [Test]
    public async Task LoadingTheTargetDoesNotDirtyTheChildAndATargetChangeDirtiesOnlyTheTarget()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );
        scenario.Database.ReturnsRow(CustomerRow(CustomerGuid));

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(Id)!;

        order.Customer!.Rename("Ana Maria");
        scenario.Database.ReturnsVersions(18);
        session.Flush();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert.That(scenario.Database.Commands[2].Sql).StartsWith("UPDATE \"customers\"");
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ANewParentAndANewChildAreInsertedParentFirstInEitherAddOrder(bool childFirst)
    {
        var scenario = new SessionScenario();

        await using var session = scenario.Factory.OpenSession();
        var customer = new Customer(CustomerId.From(CustomerGuid), "Ana");
        var order = SessionScenario.NewOrder(OrderGuid);

        order.PlaceFor(customer);

        if (childFirst)
        {
            session.Add(order);
            session.Add(customer);
        }
        else
        {
            session.Add(customer);
            session.Add(order);
        }

        scenario.Database.ReturnsVersions(18);
        session.Flush();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[0].Sql).IsEqualTo(InsertCustomer);
        await Assert.That(scenario.Database.Commands[1].Sql).StartsWith("INSERT INTO \"orders\"");
        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .EndsWith($"Guid:{CustomerGuid}");
    }

    [Test]
    public async Task ChildrenAreDeletedBeforeTheirParents()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );
        scenario.Database.ReturnsRow(CustomerRow(CustomerGuid));
        // The delete cascade loads the lines of the order before the DELETE.
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();

        // The child is loaded first, so its tracker is created first: only the ranks, not the
        // creation order, can put its DELETE before the parent's.
        var order = session.Get<Order, OrderId>(Id)!;
        var customer = session.Get<Customer, CustomerId>(CustomerId.From(CustomerGuid))!;

        // The parent is deleted first, yet the flush deletes the child first.
        session.Delete(customer);
        session.Delete(order);
        session.Flush();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(5);
        await Assert
            .That(scenario.Database.Commands[2].Sql)
            .IsEqualTo(SessionScenario.SelectOrderLines);
        await Assert.That(scenario.Database.Commands[3].Sql).StartsWith("DELETE FROM \"orders\"");
        await Assert
            .That(scenario.Database.Commands[4].Sql)
            .StartsWith("DELETE FROM \"customers\"");
    }

    [Test]
    public async Task AChildRePointedToANewParentIsUpdatedAfterTheParentInsert()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(Id)!;
        var replacement = new Customer(CustomerId.From(OtherGuid), "Bia");

        order.PlaceFor(replacement);
        session.Add(replacement);
        scenario.Database.ReturnsVersions(18);
        session.Flush();

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(InsertCustomer);
        await Assert.That(scenario.Database.Commands[2].Sql).IsEqualTo(SetCustomer);
    }

    [Test]
    public async Task AMissingRowThrowsObjectNotFoundAndIsNotCached()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );
        scenario.Database.ReturnsNoRow();
        scenario.Database.ReturnsRow(CustomerRow(CustomerGuid));

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(Id)!;

        await Assert
            .That(() => order.Customer)
            .Throws<ObjectNotFoundException>()
            .WithMessageContaining(CustomerGuid.ToString());

        // Not cached: the next access asks again, and the row now exists.
        await Assert.That(order.Customer!.Name).IsEqualTo("Ana");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
    }

    [Test]
    public async Task AnUnloadedReferenceOfADisposedSessionThrowsLazyInitialization()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );

        var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(Id)!;

        session.Dispose();

        await Assert
            .That(() => order.Customer)
            .Throws<LazyInitializationException>()
            .WithMessageContaining("Could not load Customer")
            .And.WithMessageContaining("for Order")
            .And.WithMessageContaining("Load references before disposing the session");

        // The key still reads without a session.
        await Assert.That(order.CustomerId).IsEqualTo(CustomerId.From(CustomerGuid));
    }

    [Test]
    public async Task ALoadedReferenceKeepsWorkingAfterTheSessionIsDisposed()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );
        scenario.Database.ReturnsRow(CustomerRow(CustomerGuid));

        var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(Id)!;
        var customer = order.Customer;

        session.Dispose();

        await Assert.That(ReferenceEquals(order.Customer, customer)).IsTrue();
    }

    [Test]
    public async Task AnUnloadedReferenceToADeletedTargetThrowsObjectNotFound()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(CustomerRow(CustomerGuid));
        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );

        await using var session = scenario.Factory.OpenSession();
        var customer = session.Get<Customer, CustomerId>(CustomerId.From(CustomerGuid))!;
        var order = session.Get<Order, OrderId>(Id)!;

        // Marked for deletion: Get answers null, so the lazy load finds no target (ADR-0007).
        session.Delete(customer);

        await Assert.That(() => order.Customer).Throws<ObjectNotFoundException>();
    }

    [Test]
    public async Task PreLoadingTheTargetWithGetAsyncMakesTheNextValueAnIdentityMapHit()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(
            OrderRows.Columns(OrderGuid, "draft", null, null, CustomerGuid)
        );
        scenario.Database.ReturnsRow(CustomerRow(CustomerGuid));

        await using var session = scenario.Factory.OpenSession();
        var order = (await session.GetAsync<Order, OrderId>(Id))!;
        var customer = await session.GetAsync<Customer, CustomerId>(order.CustomerId!.Value);

        await Assert.That(ReferenceEquals(order.Customer, customer)).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    private static (string Name, object? Value)[] CustomerRow(Guid id) =>
        [("id", id), ("name", "Ana"), ("xmin", 17u)];
}
