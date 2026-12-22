using System;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.Inheritance;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.Stateless;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Inheritance;

public sealed class TphStatelessTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetOfASubtypeReturnsItAndItsDescendants(SessionApi api)
    {
        var id = Guid.NewGuid();
        var world = new StatelessWorld();

        ReturnsPayment(world, id, "credit_card");

        using var session = world.Open();

        var card = await session.Get<CardPayment, Guid>(api, id);

        await Assert.That(card).IsTypeOf<CreditCardPayment>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetOfASiblingSubtypeThrowsWrongClass(SessionApi api)
    {
        var id = Guid.NewGuid();
        var world = new StatelessWorld();

        ReturnsPayment(world, id, "card");

        using var session = world.Open();

        var failure = await Assert
            .That(async () => await session.Get<WirePayment, Guid>(api, id))
            .Throws<WrongClassException>();

        await Assert.That(failure!.RootType).IsEqualTo(typeof(Payment));
        await Assert.That(failure.ExpectedType).IsEqualTo(typeof(WirePayment));
        await Assert.That(failure.Identifier).IsEqualTo(id);
    }

    [Test]
    public async Task CriteriaOverASubtypeAreStillRefused()
    {
        var world = new StatelessWorld();

        using var session = world.Open();

        await Assert.That(() => session.Query<CardPayment>()).Throws<NotSupportedException>();
        await Assert.That(world.Texts).IsEmpty();
    }

    [Test]
    [Arguments("insert")]
    [Arguments("update")]
    [Arguments("delete")]
    public async Task AnUnmappedSubtypeIsRefusedBeforeAnyStatement(string operation)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        var unmapped = new CryptoPayment(Guid.NewGuid(), 1m, "0xdead");
        Payment[] batch = [Card(), unmapped];

        using var session = world.Open();

        var single = SingleWrite(session, operation, unmapped);
        var multiple = MultipleWrite(session, operation, batch);

        await Assert.That(single).Throws<InvalidOperationException>();
        await Assert.That(multiple).Throws<InvalidOperationException>();
        await Assert.That(world.Texts).IsEmpty();
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
    }

    [Test]
    public async Task UpdateOfASubtypeSetsOnlyItsOwnColumns()
    {
        var world = new StatelessWorld();
        var wire = Wire();

        using var session = world.Open();

        session.Update(wire);

        await Assert.That(world.Texts[0]).Contains("\"iban\" =");
        await Assert.That(world.Texts[0]).DoesNotContain("last_four");
        await Assert.That(world.Texts[0]).DoesNotContain("payment_kind");
        await Assert.That(wire.Version).IsEqualTo(2);
    }

    [Test]
    public async Task UpdateThroughTheRootSetsTheColumnsOfTheRuntimeType()
    {
        var world = new StatelessWorld();
        var wire = Wire();

        using var session = world.Open();

        session.Update<Payment>(wire);

        await Assert.That(world.Texts[0]).Contains("\"iban\" =");
        await Assert.That(wire.Version).IsEqualTo(2);
    }

    [Test]
    public async Task AConcreteRootWithNothingToSetDoesNotBlockItsSubtypes()
    {
        var world = new StatelessWorld();
        NamedBadge[] badges = [new(1, "a"), new(2, "b")];

        using var session = world.Open();

        session.UpdateMultiple<Badge>(badges);

        await Assert.That(world.Texts.Count).IsEqualTo(2);
    }

    [Test]
    public async Task ATypeWithNothingToSetRefusesTheWholeBatchBeforeAnyStatement()
    {
        var world = new StatelessWorld();
        Badge[] badges = [new NamedBadge(1, "a"), new Badge(2)];

        using var session = world.Open();

        await Assert
            .That(() => session.UpdateMultiple(badges))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Badge");

        await Assert.That(world.Texts).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AHomogeneousBatchRunsOneColumnArrayUpdateForItsType(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        CreditCardPayment[] credits = [Credit(), Credit()];

        world.ReturnsOrdinals(1, 2);

        using var session = world.Open();

        await session.UpdateMultiple(api, credits);

        await Assert.That(world.Texts.Count).IsEqualTo(1);
        await Assert.That(world.Texts[0]).Contains("unnest");
        await Assert.That(world.Texts[0]).Contains("installments");
        await Assert.That(world.Texts[0]).DoesNotContain("iban");
        await Assert.That(credits[1].Version).IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMixedBatchRunsOneStatementPerTypeInOneTransaction(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        Payment[] batch = [Wire(), Card(), Credit(), Card(), Credit()];

        world.ReturnsOrdinals(1, 2).ReturnsOrdinals(1, 2);

        using var session = world.Open();

        await session.UpdateMultiple(api, batch);

        await Assert.That(world.Texts.Count).IsEqualTo(3);
        await Assert.That(world.Texts[0]).Contains("unnest");
        await Assert.That(world.Texts[0]).DoesNotContain("installments");
        await Assert.That(world.Texts[1]).Contains("unnest");
        await Assert.That(world.Texts[1]).Contains("installments");
        await Assert.That(world.Texts[2]).DoesNotContain("unnest");
        await Assert.That(world.Texts[2]).Contains("iban");
        await Assert.That(world.Driver.Commits).IsEqualTo(1);

        foreach (var payment in batch)
        {
            await Assert.That(payment.Version).IsEqualTo(2);
        }
    }

    // PostgreSQL gives every row of one transaction the same xmin, so only scripted versions can
    // tell whether each one reached the element it belongs to.
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMixedBatchGivesEachReturnedVersionToItsOwnElement(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        CheckingAccount[] checking = [new(Guid.NewGuid(), "c0", 1), new(Guid.NewGuid(), "c2", 2)];
        SavingsAccount[] savings = [new(Guid.NewGuid(), "s1", 1m), new(Guid.NewGuid(), "s3", 2m)];
        Account[] batch = [checking[0], savings[0], checking[1], savings[1]];

        world
            .ReturnsOrdinalsAndVersions<uint>((2, 102), (1, 101))
            .ReturnsOrdinalsAndVersions<uint>((1, 201), (2, 202));

        using var session = world.Open();

        await session.UpdateMultiple(api, batch);

        await Assert.That(savings[0].Version).IsEqualTo(101u);
        await Assert.That(savings[1].Version).IsEqualTo(102u);
        await Assert.That(checking[0].Version).IsEqualTo(201u);
        await Assert.That(checking[1].Version).IsEqualTo(202u);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALaterGroupsStaleRowWinsWhenItIsEarlierInTheCall(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        var wire = Wire();
        Payment[] batch = [wire, Card(), Card()];

        // The card group (tag 0) misses its second row, position 2; the wire (tag 2), sent last and
        // alone, misses position 0.
        world.ReturnsOrdinals(1);
        world.Affected = 0;

        using var session = world.Open();

        var failure = await Assert
            .That(async () => await session.UpdateMultiple(api, batch))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.Identifier).IsEqualTo(wire.Id);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(wire.Version).IsEqualTo(1);
    }

    [Test]
    public async Task AnEarlierGroupsStaleRowWinsWhenItIsEarlierInTheCall()
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        var missing = Card();
        Payment[] batch = [Card(), missing, Wire()];

        world.ReturnsOrdinals(1);
        world.Affected = 0;

        using var session = world.Open();

        var failure = await Assert
            .That(() => session.UpdateMultiple(batch))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.Identifier).IsEqualTo(missing.Id);
    }

    [Test]
    public async Task ADriverRejectionDisablesColumnArraysForThatTypeOnly()
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        var rejected = false;

        // The first execution is the column-array update of the plain cards: the driver rejects it.
        world.Driver.OnExecute = () =>
        {
            if (!rejected)
            {
                rejected = true;

                throw new NotSupportedException("arrays are not enabled for this type");
            }
        };

        world.ReturnsOrdinals(1, 2).ReturnsOrdinals(1, 2);

        using var session = world.Open();

        session.UpdateMultiple<Payment>([Card(), Card()]);
        world.Texts.Clear();
        session.UpdateMultiple<Payment>([Credit(), Credit()]);
        session.UpdateMultiple<Payment>([Card(), Card()]);

        var columnArrayUpdates = world.Texts.FindAll(text => text.Contains("unnest"));

        await Assert.That(columnArrayUpdates.Count).IsEqualTo(1);
        await Assert.That(columnArrayUpdates[0]).Contains("installments");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMixedInsertWritesEachTypesColumns(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic);
        Payment[] batch = [Card(), Wire()];

        using var session = world.Open();

        await session.InsertMultiple(api, batch);

        await Assert.That(world.Texts[0]).Contains("last_four");
        await Assert.That(world.Texts[0]).DoesNotContain("iban");
        await Assert.That(world.Texts[1]).Contains("iban");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARejectedColumnArrayUpdateStillGivesEachVersionToItsOwnElement(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        CheckingAccount[] checking = [new(Guid.NewGuid(), "c0", 1), new(Guid.NewGuid(), "c2", 2)];
        var savings = new SavingsAccount(Guid.NewGuid(), "s1", 1m);
        Account[] batch = [checking[0], savings, checking[1]];
        var executions = 0;

        // The group of one savings account is one statement; the driver then rejects the arrays of
        // the two checking accounts, which go as a batch.
        world.Driver.OnExecute = () =>
        {
            if (++executions == 2)
            {
                throw new NotSupportedException("arrays are not enabled for this type");
            }
        };

        world.Driver.Returned.AddRange([101u, 201u, 202u]);

        using var session = world.Open();

        await session.UpdateMultiple(api, batch);

        await Assert.That(savings.Version).IsEqualTo(101u);
        await Assert.That(checking[0].Version).IsEqualTo(201u);
        await Assert.That(checking[1].Version).IsEqualTo(202u);
    }

    [Test]
    public async Task ABatchWhoseTypesCannotUseColumnArraysIsNotSplitByType()
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        Payment[] batch = [Card(), Wire()];

        using var session = world.Open();

        session.UpdateMultiple(batch);

        await Assert.That(world.Driver.BatchSizes).IsEquivalentTo([2], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RefreshOfARowThatChangedTypeThrowsWrongClass(SessionApi api)
    {
        var card = Card();
        var world = new StatelessWorld();

        ReturnsPayment(world, card.Id, "wire");

        using var session = world.Open();

        await Assert
            .That(async () => await session.Refresh(api, card))
            .Throws<WrongClassException>();

        await Assert.That(card.LastFour).IsEqualTo("1111");
    }

    [Test]
    public async Task GetOfASubtypeWithALockReadsThroughTheRoot()
    {
        var id = Guid.NewGuid();
        var world = new StatelessWorld();

        ReturnsPayment(world, id, "card");

        using var session = world.Open();

        using var transaction = session.BeginTransaction();

        await Assert
            .That(() => session.Get<WirePayment, Guid>(id, LockMode.Upgrade))
            .Throws<WrongClassException>();

        await Assert.That(world.Texts[^1]).Contains("FOR UPDATE");
    }

    [Test]
    public async Task AMixedDeleteRemovesEveryTypeThroughTheRoot()
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic);
        Payment[] batch = [Card(), Wire(), Credit()];

        using var session = world.Open();

        session.DeleteMultiple(batch);

        await Assert.That(world.Driver.BatchSizes).IsEquivalentTo([3], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATenantScopedHierarchyBindsTheTenantAfterEachTypesColumns(SessionApi api)
    {
        var world = new StatelessWorld(
            tenanted: true,
            batching: WriteBatching.Atomic,
            unnestUpdates: true
        );

        var tenant = StatelessWorld.Tenant;

        ScopedVoucher[] batch =
        [
            new GiftVoucher("g1", tenant, 1m, "ana"),
            new PromoVoucher("p1", tenant, 2m, "spring"),
            new GiftVoucher("g2", Guid.Empty, 3m, "bia"),
            new PromoVoucher("p2", tenant, 4m, "fall"),
        ];

        world.ReturnsOrdinals(1, 2).ReturnsOrdinals(1, 2);

        using var session = world.Open();

        await session.UpdateMultiple(api, batch);

        await Assert.That(world.Texts.Count).IsEqualTo(2);
        await Assert.That(world.Texts[0]).Contains("\"tenant_id\" = $6");
        await Assert.That(world.Texts[1]).Contains("\"tenant_id\" = $6");
        await Assert.That(batch[2].TenantId).IsEqualTo(tenant);

        await Assert
            .That(world.Binder.Calls.Count(call => call.Contains(tenant.ToString())))
            .IsEqualTo(2);
    }

    [Test]
    public async Task AnotherTenantsEntityIsRefusedBeforeAnyStatement()
    {
        var world = new StatelessWorld(tenanted: true);
        var foreign = new GiftVoucher("g1", Guid.NewGuid(), 1m, "ana");

        using var session = world.Open();

        await Assert.That(() => session.Update(foreign)).Throws<TenantMismatchException>();
        await Assert.That(world.Texts).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AGeneratedHierarchyUpdatesEachTypeWithItsOwnColumnArrays(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        Freight[] batch = [Air(), Sea(), Air(), Sea()];

        world.ReturnsOrdinals(1, 2).ReturnsOrdinals(1, 2);

        using var session = world.Open();

        await session.UpdateMultiple(api, batch);

        await Assert.That(world.Texts.Count).IsEqualTo(2);
        await Assert.That(world.Texts[0]).Contains("unnest");
        await Assert.That(world.Texts[0]).Contains("flight");
        await Assert.That(world.Texts[0]).DoesNotContain("vessel");
        await Assert.That(world.Texts[1]).Contains("unnest");
        await Assert.That(world.Texts[1]).Contains("vessel");
        await Assert.That(world.Texts[1]).DoesNotContain("flight");
        await Assert.That(world.Driver.Commits).IsEqualTo(1);
    }

    [Test]
    public async Task AGeneratedSubtypeUpdatesOnItsOwn()
    {
        var world = new StatelessWorld();

        using var session = world.Open();

        session.Update(Sea());

        await Assert.That(world.Texts[0]).Contains("\"vessel\" =");
        await Assert.That(world.Texts[0]).Contains("\"carrier\" =");
        await Assert.That(world.Texts[0]).DoesNotContain("flight");
        await Assert.That(world.Texts[0]).DoesNotContain("\"kind\" =");
    }

    [Test]
    public async Task AGeneratedSubtypeIsReadThroughItsAbstractParent()
    {
        var id = Guid.NewGuid();
        var world = new StatelessWorld();

        world.ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(Guid));
            table.Columns.Add("revision", typeof(int));
            table.Columns.Add("weight", typeof(decimal));
            table.Columns.Add("kind", typeof(string));
            table.Columns.Add("flight", typeof(string));
            table.Columns.Add("legs", typeof(int));
            table.Columns.Add("carrier", typeof(string));
            table.Columns.Add("vessel", typeof(string));
            table.Columns.Add("berth", typeof(int));
            table.Rows.Add(id, 1, 20m, "sea", DBNull.Value, DBNull.Value, "MSC", "Aurora", 9);
        });

        using var session = world.Open();

        var freight = session.Get<CarriedFreight, Guid>(id);

        await Assert.That(freight).IsTypeOf<SeaFreight>();
    }

    private static AirFreight Air() => new AirFreight(Guid.NewGuid(), 1, 10m, "LH400", 2);

    private static SeaFreight Sea() => new SeaFreight(Guid.NewGuid(), 1, 20m, "MSC", "Aurora", 9);

    private static CardPayment Card() => new(Guid.NewGuid(), 10m, "1111");

    private static CreditCardPayment Credit() => new(Guid.NewGuid(), 20m, "2222", 3);

    private static WirePayment Wire() => new(Guid.NewGuid(), 30m, "DE89");

    private static void ReturnsPayment(StatelessWorld world, Guid id, string kind) =>
        world.ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(Guid));
            table.Columns.Add("amount", typeof(decimal));
            table.Columns.Add("version", typeof(int));
            table.Columns.Add("payment_kind", typeof(string));
            table.Columns.Add("last_four", typeof(string));
            table.Columns.Add("installments", typeof(int));
            table.Columns.Add("iban", typeof(string));
            table.Rows.Add(id, 5m, 1, kind, "4242", 2, DBNull.Value);
        });

    private static Action SingleWrite(
        IStatelessSession session,
        string operation,
        Payment payment
    ) =>
        operation switch
        {
            "insert" => () => session.Insert(payment),
            "update" => () => session.Update(payment),
            _ => () => session.Delete(payment),
        };

    private static Action MultipleWrite(
        IStatelessSession session,
        string operation,
        Payment[] batch
    ) =>
        operation switch
        {
            "insert" => () => session.InsertMultiple(batch),
            "update" => () => session.UpdateMultiple(batch),
            _ => () => session.DeleteMultiple(batch),
        };
}
