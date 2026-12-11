using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// <c>Initialize</c> and <c>InitializeAsync</c> of a reference (ADR-0022, Decision 4), over the fake
/// database: the one way a key-only reference loads its target. Tracked targets cost no statement,
/// the rest load in one statement, a missing key throws and writes nothing.
/// </summary>
public sealed class InitializeReferenceTests
{
    private const string SelectCustomer =
        "SELECT \"id\", \"name\", \"xmin\" FROM \"customers\" WHERE \"id\" = $1";

    private const string SelectCustomers =
        "SELECT \"id\", \"name\", \"xmin\" FROM \"customers\" WHERE \"id\" = ANY($1)";

    private static readonly Guid FirstOrder = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964f1");
    private static readonly Guid SecondOrder = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964f2");
    private static readonly Guid ThirdOrder = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964f3");
    private static readonly Guid Ana = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964f1");
    private static readonly Guid Bia = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964f2");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOwnerWhoseTargetIsTrackedSendsNothingAndWritesTheLoadedTarget(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));
        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));

        await using var session = scenario.Factory.OpenSession();
        var tracked = (await session.Get<Customer, CustomerId>(api, CustomerId.From(Ana)))!;
        var order = (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!;

        await session.Initialize(api, order, OrderAssociations.Customer);

        await Assert.That(order.Customer.IsLoaded).IsTrue();
        await Assert.That(ReferenceEquals(order.Customer.Target, tracked)).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOwnerWhoseTargetIsNotTrackedSendsOneSelectByKeyAndTracksTheTarget(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));
        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));

        await using var session = scenario.Factory.OpenSession();
        var order = (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!;

        await session.Initialize(api, order, OrderAssociations.Customer);

        await Assert.That(order.Customer.Target.Name).IsEqualTo("Ana");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectCustomer);
        await Assert.That(scenario.Database.Commands[1].ParameterText).IsEqualTo($"Guid:{Ana}");

        // Tracked now: a Get is an identity-map hit, and the same instance.
        await Assert
            .That(
                ReferenceEquals(
                    await session.Get<Customer, CustomerId>(api, CustomerId.From(Ana)),
                    order.Customer.Target
                )
            )
            .IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyOwnersSendOneAnyStatementWithTheDistinctUntrackedKeysInOwnerOrder(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(CustomerRow(Bia, "Bia"));
        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondOrder, "draft", null, null, Bia));
        scenario.Database.ReturnsRow(OrderRows.Columns(ThirdOrder, "draft", null, null, Ana));

        await using var session = scenario.Factory.OpenSession();

        // Bia is tracked: only Ana is asked for, once, though two orders point at her.
        _ = await session.Get<Customer, CustomerId>(api, CustomerId.From(Bia));

        List<Order> orders =
        [
            (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!,
            (await session.Get<Order, OrderId>(api, OrderId.From(SecondOrder)))!,
            (await session.Get<Order, OrderId>(api, OrderId.From(ThirdOrder)))!,
        ];

        // The statement returns Ana's row only.
        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));
        await session.Initialize(api, orders, OrderAssociations.Customer);

        // One key left: the scalar statement, not the array one.
        await Assert.That(scenario.Database.Commands[^1].Sql).IsEqualTo(SelectCustomer);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(5);
        await Assert.That(orders.TrueForAll(order => order.Customer.IsLoaded)).IsTrue();
        await Assert
            .That(ReferenceEquals(orders[0].Customer.Target, orders[2].Customer.Target))
            .IsTrue();
        await Assert.That(orders[1].Customer.Target.Name).IsEqualTo("Bia");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SeveralUntrackedKeysShareOneAnyStatementInOwnerOrder(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Bia));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondOrder, "draft", null, null, Ana));

        await using var session = scenario.Factory.OpenSession();

        List<Order> orders =
        [
            (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!,
            (await session.Get<Order, OrderId>(api, OrderId.From(SecondOrder)))!,
        ];

        scenario.Database.ReturnsRows(
            CustomerRow(Ana, "Ana"),
            [
                [Bia, "Bia", 18u],
            ]
        );
        await session.Initialize(api, orders, OrderAssociations.Customer);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert.That(scenario.Database.Commands[2].Sql).IsEqualTo(SelectCustomers);
        await Assert
            .That(scenario.Database.Commands[2].ParameterText)
            .IsEqualTo($"Guid[]:{Bia},{Ana}");
        await Assert.That(orders[0].Customer.Target.Name).IsEqualTo("Bia");
        await Assert.That(orders[1].Customer.Target.Name).IsEqualTo("Ana");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OwnersWithNoTargetOrALoadedTargetAreSkipped(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondOrder, "draft", null, null));

        await using var session = scenario.Factory.OpenSession();
        var empty = (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!;
        var loaded = (await session.Get<Order, OrderId>(api, OrderId.From(SecondOrder)))!;
        var customer = new Customer(CustomerId.From(Ana), "Ana");

        loaded.PlaceFor(customer);
        await session.Initialize(api, new[] { empty, loaded }, OrderAssociations.Customer);

        await Assert.That(empty.Customer.HasValue).IsFalse();
        await Assert.That(ReferenceEquals(loaded.Customer.Target, customer)).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AKeyWhoseTargetIsMarkedForDeletionThrowsObjectNotFound(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));
        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));

        await using var session = scenario.Factory.OpenSession();
        var customer = (await session.Get<Customer, CustomerId>(api, CustomerId.From(Ana)))!;
        var order = (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!;

        session.Delete(customer);

        await Assert
            .That(async () => await session.Initialize(api, order, OrderAssociations.Customer))
            .Throws<ObjectNotFoundException>();
        await Assert.That(order.Customer.IsLoaded).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMissingKeyThrowsNamingItWritesNoFieldAndTracksNothing(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondOrder, "draft", null, null, Bia));

        await using var session = scenario.Factory.OpenSession();

        List<Order> orders =
        [
            (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!,
            (await session.Get<Order, OrderId>(api, OrderId.From(SecondOrder)))!,
        ];

        // Ana exists, Bia has no row.
        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));

        await Assert
            .That(async () => await session.Initialize(api, orders, OrderAssociations.Customer))
            .Throws<ObjectNotFoundException>()
            .WithMessageContaining(Bia.ToString());

        // Nothing was written, and Ana's row was not published: a Get asks the database again.
        await Assert.That(orders.TrueForAll(order => !order.Customer.IsLoaded)).IsTrue();

        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));
        _ = await session.Get<Customer, CustomerId>(api, CustomerId.From(Ana));

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(4);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializingDoesNotDirtyTheOwner(SessionApi api)
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));
        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));

        await using var session = scenario.Factory.OpenSession();
        var order = (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!;

        await session.Initialize(api, order, OrderAssociations.Customer);
        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task ANullOwnerADuplicateAnUntrackedOwnerAndAForeignOwnerAreChecked()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null));

        await using var session = scenario.Factory.OpenSession();
        await using var other = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(OrderId.From(FirstOrder))!;
        var untracked = SessionScenario.NewOrder(SecondOrder);

        await Assert
            .That(() => session.Initialize((Order)null!, OrderAssociations.Customer))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => session.Initialize(new[] { order, null! }, OrderAssociations.Customer))
            .Throws<ArgumentException>()
            .WithMessageContaining("position 1");
        await Assert
            .That(() => session.Initialize(untracked, OrderAssociations.Customer))
            .Throws<ArgumentException>()
            .WithMessageContaining("not tracked by this session");
        await Assert
            .That(() => other.Initialize(order, OrderAssociations.Customer))
            .Throws<ArgumentException>()
            .WithMessageContaining("not tracked by this session");

        // The same owner twice counts once: the call is accepted and sends nothing for an empty reference.
        session.Initialize(new[] { order, order }, OrderAssociations.Customer);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task AnOwnerMarkedForDeletionIsAccepted()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));
        scenario.Database.ReturnsRow(CustomerRow(Ana, "Ana"));
        scenario.Database.ReturnsNoOrderLines();

        await using var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(OrderId.From(FirstOrder))!;

        session.Delete(order);
        session.Initialize(order, OrderAssociations.Customer);

        await Assert.That(order.Customer.Target.Name).IsEqualTo("Ana");
    }

    [Test]
    public async Task ADisposedSessionAndADescriptorOfAnotherEntityAreRefused()
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null, Ana));

        var session = scenario.Factory.OpenSession();
        var order = session.Get<Order, OrderId>(OrderId.From(FirstOrder))!;

        session.Dispose();

        await Assert
            .That(() => session.Initialize(order, OrderAssociations.Customer))
            .Throws<ObjectDisposedException>();
        await Assert
            .That(async () => await session.InitializeAsync(order, OrderAssociations.Customer))
            .Throws<ObjectDisposedException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheCollectionDescriptorLoadsTheLinesOfManyOwnersWithOneStatement(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondOrder, "draft", null, null));

        await using var session = scenario.Factory.OpenSession();

        List<Order> orders =
        [
            (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!,
            (await session.Get<Order, OrderId>(api, OrderId.From(SecondOrder)))!,
        ];

        scenario.Database.ReturnsNoOrderLines();
        await session.Initialize(api, orders, OrderAssociations.Lines);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert
            .That(scenario.Database.Commands[2].Sql)
            .IsEqualTo(SessionScenario.SelectOrderLinesOfOrders);
        await Assert
            .That(orders.TrueForAll(order => LazyCollections.IsInitialized(order.Lines)))
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheCollectionDescriptorOfOneOwnerDoesWhatInitializingItsCollectionDoes(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();

        scenario.Database.ReturnsRow(OrderRows.Columns(FirstOrder, "draft", null, null));

        await using var session = scenario.Factory.OpenSession();
        var order = (await session.Get<Order, OrderId>(api, OrderId.From(FirstOrder)))!;

        scenario.Database.ReturnsNoOrderLines();
        await session.Initialize(api, order, OrderAssociations.Lines);

        await Assert.That(LazyCollections.IsInitialized(order.Lines)).IsTrue();
        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(SessionScenario.SelectOrderLines);
    }

    private static (string Name, object? Value)[] CustomerRow(Guid id, string name) =>
        [("id", id), ("name", name), ("xmin", 17u)];
}
