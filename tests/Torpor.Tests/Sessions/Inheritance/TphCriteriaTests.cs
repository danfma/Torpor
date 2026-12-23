using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using static Torpor.Tests.Sessions.Inheritance.PaymentQueryWorld;

namespace Torpor.Tests.Sessions.Inheritance;

public sealed class TphCriteriaTests
{
    private const string Select =
        "SELECT \"id\", \"amount\", \"version\", \"payment_kind\", \"last_four\", \"installments\", \"iban\" FROM \"billing\".\"payments\"";

    [Test]
    public async Task RootQueryAddsNoDiscriminatorPredicate()
    {
        var world = new PaymentQueryWorld();
        using var session = world.Factory.OpenSession();

        session.Query<Payment>().List();

        await Assert.That(world.Texts.Single()).IsEqualTo(Select);
        await Assert.That(world.Binder.Calls).IsEmpty();
    }

    [Test]
    public async Task LeafQueryFiltersByItsDiscriminatorValue()
    {
        var world = new PaymentQueryWorld();
        using var session = world.Factory.OpenSession();

        session.Query<WirePayment>().List();

        await Assert.That(world.Texts.Single()).IsEqualTo(Select + " WHERE \"payment_kind\" = $1");
        await Assert.That(string.Join(' ', world.Binder.Calls)).IsEqualTo("Add<String>(wire)");
    }

    [Test]
    public async Task SubtreeQueryBindsPredicateThenDiscriminatorThenPaging()
    {
        var world = new PaymentQueryWorld();
        using var session = world.Factory.OpenSession();

        session
            .Query<CardPayment>()
            .Where(CardAmount.Gt(5m))
            .OrderBy(CardAmount)
            .Skip(2)
            .Take(3)
            .List();

        await Assert
            .That(world.Texts.Single())
            .IsEqualTo(
                Select
                    + " WHERE \"amount\" > $1 AND \"payment_kind\" IN ($2, $3)"
                    + " ORDER BY \"amount\" ASC LIMIT $4 OFFSET $5"
            );

        await Assert
            .That(string.Join(' ', world.Binder.Calls))
            .IsEqualTo(
                "Add<Decimal>(5) Add<String>(card) Add<String>(credit_card) Add<Int32>(3) Add<Int32>(2)"
            );
    }

    [Test]
    public async Task SubtypeCountFiltersByTheDiscriminator()
    {
        var world = new PaymentQueryWorld();
        using var session = world.Factory.OpenSession();

        session.Query<WirePayment>().Count();

        await Assert.That(world.Texts.Single()).Contains("WHERE \"payment_kind\" = $1");
        await Assert.That(string.Join(' ', world.Binder.Calls)).IsEqualTo("Add<String>(wire)");
    }

    [Test]
    public async Task TenantScopedSubtypeQueryBindsPredicateThenDiscriminatorThenTenantThenPaging()
    {
        var tenant = Guid.Parse("7d3f6f0a-2b1c-4a57-9a53-0d5c8a3e4b11");
        var binder = new RecordingBinder();
        var texts = new List<string>();

        var driver = new ScriptedDriver
        {
            ReaderFor = command =>
            {
                texts.Add(command.CommandText);

                return new ArrayRowReader([], []);
            },
        };

        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            binder,
            new ScriptedDataSource(driver)
        );

        var factory = SessionFactory.Create(provider, static catalog =>
        {
            catalog.Add<ScopedVoucherPersistence, ScopedVoucher, string, ScopedVoucherSnapshot>();

            catalog.AddSubclass<ScopedVoucher, GiftVoucher>(DiscriminatorFilter.Of("gift"));
        });

        var amount = Column<GiftVoucher, decimal>.Generated(
            ScopedVoucherPersistence.Shape,
            ScopedVoucherPersistence.AmountOrdinal,
            "Value",
            static (value, sink) => sink.Add(value),
            static (reader, ordinal) => reader.GetDecimal(ordinal)
        );

        using var session = factory.OpenSession(TenantIdentifier.From(tenant));

        session.Query<GiftVoucher>().Where(amount.Gt(5m)).Take(3).List();

        await Assert
            .That(texts.Single())
            .IsEqualTo(
                "SELECT \"code\", \"tenant_id\", \"amount\", \"version\", \"voucher_kind\", \"recipient\", \"campaign\""
                    + " FROM \"billing\".\"vouchers\""
                    + " WHERE \"amount\" > $1 AND \"voucher_kind\" = $2 AND \"tenant_id\" = $3 LIMIT $4"
            );

        await Assert
            .That(string.Join(' ', binder.Calls))
            .IsEqualTo($"Add<Decimal>(5) Add<String>(gift) Add<Guid>({tenant}) Add<Int32>(3)");
    }

    [Test]
    public async Task LockedSubtypeQueryKeepsTheDiscriminatorPredicate()
    {
        var world = new PaymentQueryWorld();
        world.Rows.Add(Wire(Guid.NewGuid()));
        using var session = world.Factory.OpenSession();
        using var transaction = session.BeginTransaction();

        var wires = session.Query<WirePayment>().SetLockMode(LockMode.Upgrade).List();

        await Assert.That(wires.Count).IsEqualTo(1);

        await Assert
            .That(world.Texts.Single())
            .IsEqualTo(Select + " WHERE \"payment_kind\" = $1 FOR UPDATE");
    }

    [Test]
    public async Task ReadOnlySubtypeQueryReadsReadOnlyInstances()
    {
        var world = new PaymentQueryWorld();
        world.Rows.Add(Card(Guid.NewGuid()));
        using var session = world.Factory.OpenSession();

        var card = session.Query<CardPayment>().SetReadOnly(true).UniqueResult();

        await Assert.That(session.IsReadOnly(card!)).IsTrue();
        await Assert.That(world.Texts.Single()).Contains("\"payment_kind\" IN ($1, $2)");
    }

    [Test]
    [Arguments("card", false)]
    [Arguments("credit_card", false)]
    [Arguments("wire", true)]
    public async Task NativeEntityQueryOfASubtypeRefusesARowOfAnotherSubtree(
        string kind,
        bool refused
    )
    {
        var world = new PaymentQueryWorld();
        var id = Guid.NewGuid();

        world.Rows.Add(
            kind == "wire"
                ? Wire(id)
                : [id, 10m, 1, kind, "4242", kind == "card" ? DBNull.Value : 3, DBNull.Value]
        );

        using var session = world.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT * FROM p").AddEntity<CardPayment>();

        if (refused)
        {
            var failure = await Assert.That(() => query.List()).Throws<WrongClassException>();

            await Assert.That(failure!.ExpectedType).IsEqualTo(typeof(CardPayment));
            await Assert.That(((Session)session).FootprintOf<Payment>().EntrySlots).IsEqualTo(0);
        }
        else
        {
            await Assert.That(query.List().Count).IsEqualTo(1);
        }
    }

    /// <summary>One string per tracked row is the whole cost of the check (ADR-0034, Section 5).</summary>
    [Test]
    public async Task ANativeHitOfATrackedSubtypeReadsItsDiscriminatorOnce()
    {
        var world = new PaymentQueryWorld();
        world.Rows.Add(PaymentQueryWorld.Card(Guid.NewGuid()));
        using var session = world.Factory.OpenSession();
        session.Query<CardPayment>().List();
        world.TextReads.Clear();

        session
            .CreateSQLQuery($"SELECT * FROM p")
            .AddEntity<CardPayment>(EntityRefresh.Version)
            .List();

        await Assert
            .That(world.TextReads.Count(static column => column == "payment_kind"))
            .IsEqualTo(1);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task NativeEntityQueryOfASubtypeRefusesAForeignRowOfATrackedEntity(
        bool inTransaction
    )
    {
        var world = new PaymentQueryWorld();
        var id = Guid.NewGuid();
        world.Rows.Add(Card(id));
        using var session = world.Factory.OpenSession();
        var card = session.Query<CardPayment>().UniqueResult()!;
        using var transaction = inTransaction ? session.BeginTransaction() : null;

        world.Rows[0] = Wire(id, 99m);

        var failure = await Assert
            .That(() => session.CreateSQLQuery($"SELECT * FROM p").AddEntity<CardPayment>().List())
            .Throws<WrongClassException>();

        await Assert.That(failure!.DiscriminatorValue).IsEqualTo("wire");
        await Assert.That(card.Amount).IsEqualTo(10m);
    }

    [Test]
    public async Task NativeEntityQueryOfASubtypeRefusesAForeignDuplicateOfAStagedRow()
    {
        var world = new PaymentQueryWorld();
        var id = Guid.NewGuid();
        world.Rows.Add(Card(id));
        world.Rows.Add(Wire(id));
        using var session = world.Factory.OpenSession();

        var failure = await Assert
            .That(() => session.CreateSQLQuery($"SELECT * FROM p").AddEntity<CardPayment>().List())
            .Throws<WrongClassException>();

        await Assert.That(failure!.DiscriminatorValue).IsEqualTo("wire");
        await Assert.That(((Session)session).FootprintOf<Payment>().EntrySlots).IsEqualTo(0);
    }

    [Test]
    public async Task NativeEntityQueryOfASubtypeNeedsTheDiscriminatorColumn()
    {
        var world = new PaymentQueryWorld
        {
            Header = ["id", "amount", "version", "last_four", "installments", "iban"],
        };

        using var session = world.Factory.OpenSession();

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT * FROM p").AddEntity<CardPayment>().List())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("payment_kind");
    }

    [Test]
    public async Task StatelessSubtypeQueryFiltersAndReadsUntracked()
    {
        var world = new PaymentQueryWorld();
        world.Rows.Add(Card(Guid.NewGuid()));
        using var session = world.Factory.OpenStatelessSession();

        var first = session.Query<CardPayment>().UniqueResult();
        var second = session.Query<CardPayment>().UniqueResult();

        await Assert.That(first).IsNotNull();
        await Assert.That(ReferenceEquals(first, second)).IsFalse();
        await Assert.That(world.Texts[0]).Contains("\"payment_kind\" IN ($1, $2)");
    }

    [Test]
    public async Task StatelessSubtypeReadsRefuseARowOfAnotherSubtree()
    {
        var world = new PaymentQueryWorld();
        var id = Guid.NewGuid();
        world.Rows.Add(Wire(id));
        using var session = world.Factory.OpenStatelessSession();

        await Assert
            .That(() => session.CreateSQLQuery($"SELECT * FROM p").AddEntity<CardPayment>().List())
            .Throws<WrongClassException>();
    }

    /// <summary>A query and a Get of one subclass share the session's cached reader.</summary>
    [Test]
    public async Task AStatelessGetOfASubclassReadsItBeforeAndAfterAQueryOfIt()
    {
        var world = new PaymentQueryWorld();
        var id = Guid.NewGuid();
        world.Rows.Add(Card(id));
        using var session = world.Factory.OpenStatelessSession();

        var before = session.Get<CardPayment, Guid>(id);
        var queried = session.Query<CardPayment>().UniqueResult();
        var after = session.Get<CardPayment, Guid>(id);

        await Assert.That(before!.Id).IsEqualTo(id);
        await Assert.That(queried!.Id).IsEqualTo(id);
        await Assert.That(after!.Id).IsEqualTo(id);
    }

    [Test]
    public async Task RootKeyEqualityFiltersASubtypeQuery()
    {
        var world = new PaymentQueryWorld();
        var id = Guid.NewGuid();
        using var session = world.Factory.OpenSession();

        session
            .Query<WirePayment>()
            .Where(
                IdentifierCriteria.RootEq<
                    WirePayment,
                    Payment,
                    Guid,
                    PaymentSnapshot,
                    PaymentPersistence
                >(id)
            )
            .List();

        await Assert
            .That(world.Texts.Single())
            .IsEqualTo(Select + " WHERE \"id\" = $1 AND \"payment_kind\" = $2");

        await Assert
            .That(string.Join(' ', world.Binder.Calls))
            .IsEqualTo($"Add<Guid>({id}) Add<String>(wire)");
    }

    [Test]
    public async Task RenderContextsOfDifferentSubtypesAreNotEqual()
    {
        var world = new PaymentQueryWorld();
        var cards = DiscriminatorFilter.Of("card", "credit_card");
        var wires = DiscriminatorFilter.Of("wire");

        CriteriaRenderContext Context(DiscriminatorFilter? filter) =>
            new(
                Torpor.Sql.Dialects.PostgreSqlDialect.Instance,
                world.Binder.Placeholders,
                new CriteriaSource(PaymentPersistence.Shape, filter)
            );

        await Assert.That(Context(cards).Equals(Context(wires))).IsFalse();
        await Assert.That(Context(cards).Equals(Context(null))).IsFalse();

        await Assert
            .That(Context(cards).Equals(Context(DiscriminatorFilter.Of("credit_card", "card"))))
            .IsTrue();
    }
}
