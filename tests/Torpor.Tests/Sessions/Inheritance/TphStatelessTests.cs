using System;
using System.Data;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.Stateless;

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

        Action single = operation switch
        {
            "insert" => () => session.Insert<Payment>(unmapped),
            "update" => () => session.Update<Payment>(unmapped),
            _ => () => session.Delete<Payment>(unmapped),
        };
        Action multiple = operation switch
        {
            "insert" => () => session.InsertMultiple(batch),
            "update" => () => session.UpdateMultiple(batch),
            _ => () => session.DeleteMultiple(batch),
        };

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
    public async Task AMixedInsertRunsInOneTransactionWithEachTypesColumns(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic);
        Payment[] batch = [Card(), Wire()];

        using var session = world.Open();

        await session.InsertMultiple(api, batch);

        await Assert.That(world.Texts[0]).Contains("last_four");
        await Assert.That(world.Texts[0]).DoesNotContain("iban");
        await Assert.That(world.Texts[1]).Contains("iban");
        await Assert.That(world.Driver.Commits).IsEqualTo(1);
    }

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
}
