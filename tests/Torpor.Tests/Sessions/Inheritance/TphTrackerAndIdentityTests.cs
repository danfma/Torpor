using System;
using System.Collections;
using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Inheritance;

public sealed class TphTrackerAndIdentityTests
{
    [Test]
    public async Task RootAndSubtypeGetShareSingleIdentityAndSingleSql()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCard(id, 42.50m, "4242");

        using var session = world.Factory.OpenSession();

        var asRoot = session.Get<Payment, Guid>(id);
        var asCard = session.Get<CardPayment, Guid>(id);

        await Assert.That(asRoot).IsNotNull();
        await Assert.That(ReferenceEquals(asRoot, asCard)).IsTrue();
        await Assert.That(world.Texts.Count).IsEqualTo(1);
    }

    [Test]
    public async Task SubtypeThenRootGetShareSingleIdentityAndSingleSql()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCreditCard(id, 99.00m, "1234", 6);

        using var session = world.Factory.OpenSession();

        var asCredit = session.Get<CreditCardPayment, Guid>(id);
        var asCard = session.Get<CardPayment, Guid>(id);
        var asRoot = session.Get<Payment, Guid>(id);

        await Assert.That(asCredit).IsNotNull();
        await Assert.That(ReferenceEquals(asCredit, asCard)).IsTrue();
        await Assert.That(ReferenceEquals(asCredit, asRoot)).IsTrue();
        await Assert.That(world.Texts.Count).IsEqualTo(1);
    }

    [Test]
    public async Task ASubclassQueryIsRefusedUntilItFiltersByDiscriminator()
    {
        var world = new PaymentWorld().WithWire(Guid.NewGuid(), 10m, "DE89");

        using var session = world.Factory.OpenSession();

        Func<Task>[] queries =
        [
            () => Task.FromResult(session.Query<CardPayment>().List()),
            () => Task.FromResult(session.Query<CardPayment>().Count()),
            async () => await session.Query<CardPayment>().ListAsync(),
            async () => await session.Query<CardPayment>().CountAsync(),
        ];

        foreach (var query in queries)
        {
            var failure = await Assert.That(query).Throws<NotSupportedException>();

            await Assert.That(failure!.Message).Contains(nameof(CardPayment));

            await Assert
                .That(failure.Message)
                .Contains($"query its root '{typeof(Payment).FullName}' instead");
        }

        await Assert.That(world.Texts).IsEmpty();
    }

    /// <summary>The limits of a stateless session the diagnostics guide lists.</summary>
    [Test]
    public async Task AStatelessSessionRefusesWhatItCannotDoWithAHierarchyYet()
    {
        var world = new PaymentWorld();

        using var session = world.Factory.OpenStatelessSession();

        await Assert.That(() => session.Query<CardPayment>()).Throws<NotSupportedException>();

        await Assert
            .That(() => session.Update<Payment>(new CardPayment(Guid.NewGuid(), 10m, "1111")))
            .Throws<NotSupportedException>();

        await Assert.That(world.Texts).IsEmpty();
    }

    [Test]
    public async Task ColdGetForWrongSubtypeThrowsWrongClassAndLeavesSessionClean()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCard(id, 10m, "1111");

        using var session = world.Factory.OpenSession();

        var ex = await Assert
            .That(() => session.Get<WirePayment, Guid>(id))
            .Throws<WrongClassException>();

        await Assert.That(ex!.RootType).IsEqualTo(typeof(Payment));
        await Assert.That(ex.ExpectedType).IsEqualTo(typeof(WirePayment));
        await Assert.That(ex.Identifier).IsEqualTo(id);
        await Assert.That(((Session)session).FootprintOf<Payment>().EntrySlots).IsEqualTo(0);
    }

    [Test]
    public async Task WarmGetForWrongSubtypeThrowsBeforePromoteAndLeavesReadOnlyCardUntouched()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCard(id, 10m, "1111");

        using var session = world.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var card = session.Get<CardPayment, Guid>(id)!;

        await Assert.That(session.IsReadOnly(card)).IsTrue();

        session.DefaultReadOnly = false;

        await Assert.That(() => session.Get<WirePayment, Guid>(id)).Throws<WrongClassException>();

        await Assert.That(session.IsReadOnly(card)).IsTrue();
    }

    [Test]
    public async Task WarmGetForWrongSubtypeWhenEntryIsRemovedReturnsNull()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCard(id, 10m, "1111");

        using var session = world.Factory.OpenSession();

        var card = session.Get<CardPayment, Guid>(id)!;

        session.Delete(card);

        var result = session.Get<WirePayment, Guid>(id);

        await Assert.That(result).IsNull();
    }

    [Test]
    public async Task WarmGetLockedChecksSubtypeBeforeSendingLock()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCard(id, 10m, "1111", version: 1);

        using var session = world.Factory.OpenSession();

        _ = session.Get<CardPayment, Guid>(id)!;
        world.WithCard(id, 10m, "1111", version: 2);

        using var transaction = session.BeginTransaction();

        await Assert
            .That(() => session.Get<WirePayment, Guid>(id, LockMode.Upgrade))
            .Throws<WrongClassException>();

        // Only the initial load ran; FOR UPDATE was never sent for the wrong subtype.
        await Assert.That(world.Texts.Count).IsEqualTo(1);
    }

    [Test]
    public async Task CollationCollisionChecksSubtypeBeforePromotingOrThrowingStale()
    {
        var tenant = Guid.NewGuid();
        var world = new VoucherWorld().WithGift("ABC", tenant, 25m, "Alice", version: 1);

        using var session = world.Factory.OpenSession(TenantIdentifier.From(tenant));

        var gift = session.Get<GiftVoucher, string>("ABC")!;

        session.SetReadOnly(gift, true);

        // Database returns "ABC" for lowercase request "abc" with a newer version.
        world.AliasRow("abc", "ABC", version: 2);

        using var transaction = session.BeginTransaction();

        await Assert
            .That(() => session.Get<PromoVoucher, string>("abc", LockMode.Upgrade))
            .Throws<WrongClassException>();

        await Assert.That(session.IsReadOnly(gift)).IsTrue();
    }

    [Test]
    public async Task ForeignTenantRowThrowsTenantMismatchBeforeWrongClass()
    {
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var world = new VoucherWorld().WithGift("V1", tenantB, 50m, "Bob");

        using var session = world.Factory.OpenSession(TenantIdentifier.From(tenantA));

        await Assert
            .That(() => session.Get<PromoVoucher, string>("V1"))
            .Throws<TenantMismatchException>();
    }

    [Test]
    public async Task ContainsReadOnlyAndEvictShareRootEntryEvenWhenRootWasLoadedFirst()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCard(id, 15m, "9999");

        using var session = world.Factory.OpenSession();

        var root = session.Get<Payment, Guid>(id)!;
        var card = (CardPayment)root;

        await Assert.That(session.Contains(card)).IsTrue();

        session.SetReadOnly(root, true);
        await Assert.That(session.IsReadOnly(card)).IsTrue();

        session.SetReadOnly(card, false);
        await Assert.That(session.IsReadOnly(root)).IsFalse();

        session.Evict(card);
        await Assert.That(session.Contains(root)).IsFalse();
        await Assert.That(session.Contains(card)).IsFalse();
    }

    [Test]
    public async Task UnmappedClrSubtypeIsRefusedOnAddDeleteAndSetReadOnly()
    {
        var world = new PaymentWorld();

        using var session = world.Factory.OpenSession();

        var crypto = new CryptoPayment(Guid.NewGuid(), 100m, "0xabc");

        await Assert.That(() => session.Add<Payment>(crypto)).Throws<InvalidOperationException>();

        await Assert
            .That(() => session.Add<CardPayment>(crypto))
            .Throws<InvalidOperationException>();

        await Assert
            .That(() => session.Delete<Payment>(crypto))
            .Throws<InvalidOperationException>();

        await Assert
            .That(() => session.SetReadOnly<Payment>(crypto, true))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task AddFlushUpdateAndDeleteUsePerTypeTagStatementsAndNeverDuplicateFlushOrder()
    {
        var cardId = Guid.NewGuid();
        var wireId = Guid.NewGuid();
        var world = new PaymentWorld();

        using var session = world.Factory.OpenSession();

        var card = new CardPayment(cardId, 10m, "1111");
        var wire = new WirePayment(wireId, 20m, "DE89370400440532013000");

        session.Add<CardPayment>(card);
        session.Add<WirePayment>(wire);
        session.Flush();

        await Assert
            .That(world.Writes[0])
            .IsEqualTo(
                "INSERT INTO \"billing\".\"payments\" (\"id\", \"amount\", \"version\", \"payment_kind\", \"last_four\") VALUES ($1, $2, $3, $4, $5)"
            );

        await Assert
            .That(world.Writes[1])
            .IsEqualTo(
                "INSERT INTO \"billing\".\"payments\" (\"id\", \"amount\", \"version\", \"payment_kind\", \"iban\") VALUES ($1, $2, $3, $4, $5)"
            );

        // Two entries once in the root tracker (not double-counted by SubtypeTracker).
        await Assert.That(world.Writes.Count).IsEqualTo(2);

        card.LastFour = "2222";
        session.Flush();

        await Assert
            .That(world.Writes[2])
            .IsEqualTo(
                "UPDATE \"billing\".\"payments\" SET \"last_four\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4"
            );

        session.Delete<CardPayment>(card);
        session.Flush();

        await Assert
            .That(world.Writes[3])
            .IsEqualTo(
                "DELETE FROM \"billing\".\"payments\" WHERE \"id\" = $1 AND \"version\" = $2"
            );
    }

    [Test]
    public async Task LoadLockedAndLoadLockedAsVerifyTypeTagWithoutHydratingNullSiblingColumns()
    {
        var tenant = Guid.NewGuid();
        var world = new VoucherWorld().WithGift("ABC", tenant, 25m, "Alice", version: 1);

        using var session = world.Factory.OpenSession(TenantIdentifier.From(tenant));

        var gift = session.Get<GiftVoucher, string>("ABC")!;

        // External writer changed discriminator to "promo" with SQL NULL in non-nullable campaign
        // and bumped version to 2; collation collision returns "ABC" when requesting "abc".
        world.ReplaceWithPromoNullCampaign("ABC", tenant, 25m, version: 2);
        world.AliasRow("abc", "ABC", version: 2);

        using var transaction = session.BeginTransaction();

        var rootEx = await Assert
            .That(() => session.Get<ScopedVoucher, string>("abc", LockMode.Upgrade))
            .Throws<WrongClassException>();

        await Assert.That(rootEx!.DiscriminatorValue).IsEqualTo("promo");
        await Assert.That(rootEx.ExpectedType).IsEqualTo(typeof(GiftVoucher));

        var subEx = await Assert
            .That(() => session.Get<GiftVoucher, string>("abc", LockMode.Upgrade))
            .Throws<WrongClassException>();

        await Assert.That(subEx!.DiscriminatorValue).IsEqualTo("promo");
        await Assert.That(subEx.ExpectedType).IsEqualTo(typeof(GiftVoucher));
        await Assert.That(ReferenceEquals(gift, session.Get<GiftVoucher, string>("ABC"))).IsTrue();
    }

    [Test]
    public async Task MaterializeLockedAndMaterializeLockedAsVerifyTypeTagBeforeStaleRow()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCard(id, 10m, "1111", version: 1);
        var compiled = CompiledCatalog.Compile(PaymentWorld.NewCatalog(), world.Provider);
        var trackers = new EntityTrackers(compiled, new NoLoaderSession());
        var root = trackers.For<Payment, Guid>();
        var cardTracker = trackers.For<CardPayment, Guid>();

        using (
            var initial = NewPaymentReader([
                [id, 10m, 1, "card", "1111", DBNull.Value, DBNull.Value],
            ])
        )
        {
            initial.Read();
            _ = root.Load(initial, id, ReadMode.NoPromotion);
        }

        using var changed = NewPaymentReader([
            [id, 10m, 2, "wire", DBNull.Value, DBNull.Value, DBNull.Value],
        ]);

        changed.Read();

        var rootEx = await Assert
            .That(() =>
                root.MaterializeLocked(
                    changed,
                    default(OrderedColumns),
                    ReadMode.NoPromotion,
                    out _
                )
            )
            .Throws<WrongClassException>();

        await Assert.That(rootEx!.DiscriminatorValue).IsEqualTo("wire");

        var subEx = await Assert
            .That(() =>
                cardTracker.MaterializeLocked(
                    changed,
                    default(OrderedColumns),
                    ReadMode.NoPromotion,
                    out _
                )
            )
            .Throws<WrongClassException>();

        await Assert.That(subEx!.DiscriminatorValue).IsEqualTo("wire");
    }

    [Test]
    public async Task MaterializeWithVersionRefreshOrPromoteVerifiesTypeTagAndRespectsTenantPrecedence()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCard(id, 10m, "1111", version: 1);
        var compiled = CompiledCatalog.Compile(PaymentWorld.NewCatalog(), world.Provider);
        var trackers = new EntityTrackers(compiled, new NoLoaderSession());
        var root = trackers.For<Payment, Guid>();
        var cardTracker = trackers.For<CardPayment, Guid>();
        CardPayment card;

        using (
            var initial = NewPaymentReader([
                [id, 10m, 1, "card", "1111", DBNull.Value, DBNull.Value],
            ])
        )
        {
            initial.Read();
            card = cardTracker.Load(initial, id, ReadMode.NoPromotion)!;
        }

        root.SetReadOnly(card, true);

        using var changed = NewPaymentReader([
            [id, 10m, 9, "wire", DBNull.Value, DBNull.Value, DBNull.Value],
        ]);

        changed.Read();

        // EntityRefresh.Version on root and subtype.
        var rootVerEx = await Assert
            .That(() =>
                root.Materialize(
                    changed,
                    default(OrderedColumns),
                    EntityRefresh.Version,
                    ReadMode.NoPromotion,
                    out _
                )
            )
            .Throws<WrongClassException>();

        await Assert.That(rootVerEx!.DiscriminatorValue).IsEqualTo("wire");
        await Assert.That(card.Version).IsEqualTo(1);

        var subVerEx = await Assert
            .That(() =>
                cardTracker.Materialize(
                    changed,
                    default(OrderedColumns),
                    EntityRefresh.Version,
                    ReadMode.NoPromotion,
                    out _
                )
            )
            .Throws<WrongClassException>();

        await Assert.That(subVerEx!.DiscriminatorValue).IsEqualTo("wire");
        await Assert.That(card.Version).IsEqualTo(1);

        // Promote on Materialize and MaterializeAs.
        var rootPromoteEx = await Assert
            .That(() =>
                root.Materialize(
                    changed,
                    default(OrderedColumns),
                    EntityRefresh.None,
                    ReadMode.Explicit(readOnly: false),
                    out _
                )
            )
            .Throws<WrongClassException>();

        await Assert.That(rootPromoteEx!.DiscriminatorValue).IsEqualTo("wire");
        await Assert.That(root.IsReadOnly(card)).IsTrue();

        var subPromoteEx = await Assert
            .That(() =>
                cardTracker.Materialize(
                    changed,
                    default(OrderedColumns),
                    EntityRefresh.None,
                    ReadMode.Explicit(readOnly: false),
                    out _
                )
            )
            .Throws<WrongClassException>();

        await Assert.That(subPromoteEx!.DiscriminatorValue).IsEqualTo("wire");
        await Assert.That(root.IsReadOnly(card)).IsTrue();

        // Staged variants.
        var staging = new CallStaging();

        staging.Open(root.StagingTarget);
        staging.Open(cardTracker.StagingTarget);

        try
        {
            await Assert
                .That(() =>
                    root.MaterializeStaged(
                        changed,
                        default(OrderedColumns),
                        EntityRefresh.Version,
                        ReadMode.NoPromotion,
                        out _
                    )
                )
                .Throws<WrongClassException>();

            await Assert
                .That(() =>
                    cardTracker.MaterializeStaged(
                        changed,
                        default(OrderedColumns),
                        EntityRefresh.None,
                        ReadMode.Explicit(readOnly: false),
                        out _
                    )
                )
                .Throws<WrongClassException>();
        }
        finally
        {
            staging.Drop();
        }

        // TenantMismatchException still beats WrongClassException during Promote.
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var voucherWorld = new VoucherWorld().WithGift("T1", tenantA, 10m, "Alice", version: 1);

        using var voucherSession = voucherWorld.Factory.OpenSession(TenantIdentifier.From(tenantA));

        var gift = voucherSession.Get<GiftVoucher, string>("T1")!;

        voucherSession.SetReadOnly(gift, true);
        gift.TenantId = tenantB;
        voucherWorld.ReplaceWithPromoNullCampaign("T1", tenantA, 10m, version: 2);

        var code = "T1";

        await Assert
            .That(() =>
                voucherSession
                    .CreateSQLQuery(
                        $"SELECT code, tenant_id, amount, version, voucher_kind, recipient, campaign FROM billing.vouchers WHERE code = {code}"
                    )
                    .SetReadOnly(false)
                    .AddEntity<GiftVoucher>(EntityRefresh.None)
                    .List()
            )
            .Throws<TenantMismatchException>();
    }

    [Test]
    public async Task RemovedEntryWithVersionRefreshVerifiesTypeTagBeforeAdoptingSiblingVersion()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCard(id, 10m, "1111", version: 1);
        var compiled = CompiledCatalog.Compile(PaymentWorld.NewCatalog(), world.Provider);
        var trackers = new EntityTrackers(compiled, new NoLoaderSession());
        var root = trackers.For<Payment, Guid>();
        var cardTracker = trackers.For<CardPayment, Guid>();
        CardPayment card;

        using (
            var initial = NewPaymentReader([
                [id, 10m, 1, "card", "1111", DBNull.Value, DBNull.Value],
            ])
        )
        {
            initial.Read();
            card = cardTracker.Load(initial, id, ReadMode.NoPromotion)!;
        }

        _ = cardTracker.Delete(card);

        using var changed = NewPaymentReader([
            [id, 10m, 2, "wire", DBNull.Value, DBNull.Value, DBNull.Value],
        ]);

        changed.Read();

        var rootEx = await Assert
            .That(() =>
                root.Materialize(
                    changed,
                    default(OrderedColumns),
                    EntityRefresh.Version,
                    ReadMode.NoPromotion,
                    out _
                )
            )
            .Throws<WrongClassException>();

        await Assert.That(rootEx!.DiscriminatorValue).IsEqualTo("wire");
        await Assert.That(card.Version).IsEqualTo(1);

        var subEx = await Assert
            .That(() =>
                cardTracker.Materialize(
                    changed,
                    default(OrderedColumns),
                    EntityRefresh.Version,
                    ReadMode.NoPromotion,
                    out _
                )
            )
            .Throws<WrongClassException>();

        await Assert.That(subEx!.DiscriminatorValue).IsEqualTo("wire");
        await Assert.That(card.Version).IsEqualTo(1);
    }

    [Test]
    public async Task CallStagingDeduplicatesRootAndSubtypeTrackerViaStagingTarget()
    {
        var world = new PaymentWorld();
        var compiled = CompiledCatalog.Compile(PaymentWorld.NewCatalog(), world.Provider);
        var trackers = new EntityTrackers(compiled, new NoLoaderSession());

        var root = trackers.For<Payment, Guid>();
        var card = trackers.For<CardPayment, Guid>();

        await Assert.That(ReferenceEquals(card.StagingTarget, root)).IsTrue();

        var staging = new CallStaging();

        staging.Open(root.StagingTarget);
        staging.Open(card.StagingTarget);

        // Proves only one OpenStaging occurred and the shared set is live.
        await Assert
            .That(() => new CallStaging().Open(card.StagingTarget))
            .Throws<InvalidOperationException>();

        staging.Publish();

        // After publish, the single shared set is closed and can be opened again cleanly.
        var next = new CallStaging();

        next.Open(card.StagingTarget);
        next.Drop();
    }

    [Test]
    public async Task RefreshWithChangedDiscriminatorThrowsWrongClassAndLeavesEntityUntouched()
    {
        var id = Guid.NewGuid();
        var world = new PaymentWorld().WithCard(id, 10m, "1111");

        using var session = world.Factory.OpenSession();

        var card = session.Get<CardPayment, Guid>(id)!;

        // Change database row discriminator externally to wire.
        world.WithWire(id, 99m, "DE00");

        await Assert
            .That(() =>
                session
                    .CreateSQLQuery(
                        $"SELECT \"id\", \"amount\", \"version\", \"payment_kind\", \"last_four\", \"installments\", \"iban\" FROM \"billing\".\"payments\""
                    )
                    .AddEntity<Payment>(EntityRefresh.Full)
                    .List()
            )
            .Throws<WrongClassException>();

        await Assert.That(card.Amount).IsEqualTo(10m);
        await Assert.That(card.LastFour).IsEqualTo("1111");
    }

    private sealed class PaymentWorld
    {
        private readonly Dictionary<Guid, object[]> _rows = [];

        public PaymentWorld()
        {
            var driver = new ScriptedDriver { ReaderFor = Read, AffectedFor = Affect };

            Provider = new DatabaseProvider(
                PostgreSqlDialect.Instance,
                Binder,
                new ScriptedDataSource(driver)
            )
            {
                WriteBatching = WriteBatching.None,
            };

            Factory = SessionFactory.Create(Provider, static catalog => Register(catalog));
        }

        public RecordingBinder Binder { get; } = new();

        public DatabaseProvider Provider { get; }

        public SessionFactory Factory { get; }

        public List<string> Texts { get; } = [];

        public List<string> Writes { get; } = [];

        public static MappingCatalog NewCatalog()
        {
            var catalog = new MappingCatalog();

            Register(catalog);

            return catalog;
        }

        public PaymentWorld WithCard(Guid id, decimal amount, string lastFour, int version = 1)
        {
            _rows[id] = [id, amount, version, "card", lastFour, DBNull.Value, DBNull.Value];

            return this;
        }

        public PaymentWorld WithCreditCard(
            Guid id,
            decimal amount,
            string lastFour,
            int installments,
            int version = 1
        )
        {
            _rows[id] = [id, amount, version, "credit_card", lastFour, installments, DBNull.Value];

            return this;
        }

        public PaymentWorld WithWire(Guid id, decimal amount, string iban, int version = 1)
        {
            _rows[id] = [id, amount, version, "wire", DBNull.Value, DBNull.Value, iban];

            return this;
        }

        private static void Register(MappingCatalog catalog)
        {
            catalog.Add<PaymentPersistence, Payment, Guid, PaymentSnapshot>();
            catalog.AddSubclass<Payment, CardPayment>();
            catalog.AddSubclass<Payment, CreditCardPayment>();
            catalog.AddSubclass<Payment, WirePayment>();
        }

        private int Affect(DbCommand command)
        {
            Texts.Add(command.CommandText);
            Writes.Add(command.CommandText);

            return 1;
        }

        private ArrayRowReader Read(DbCommand command)
        {
            Texts.Add(command.CommandText);

            if (
                command.CommandText.StartsWith("INSERT", StringComparison.Ordinal)
                || command.CommandText.StartsWith("UPDATE", StringComparison.Ordinal)
                || command.CommandText.StartsWith("DELETE", StringComparison.Ordinal)
            )
            {
                Writes.Add(command.CommandText);
            }

            if (command.CommandText.StartsWith("SELECT", StringComparison.Ordinal))
            {
                var rows = _rows.Values.ToList();

                return new ArrayRowReader(
                    [
                        "id",
                        "amount",
                        "version",
                        "payment_kind",
                        "last_four",
                        "installments",
                        "iban",
                    ],
                    rows
                );
            }

            return new ArrayRowReader([], []);
        }
    }

    private sealed class VoucherWorld
    {
        private readonly Dictionary<string, object[]> _rows = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _aliases = new(StringComparer.Ordinal);

        public VoucherWorld()
        {
            var driver = new ScriptedDriver { ReaderFor = Read, AffectedFor = _ => 1 };
            var provider = new DatabaseProvider(
                PostgreSqlDialect.Instance,
                Binder,
                new ScriptedDataSource(driver)
            )
            {
                WriteBatching = WriteBatching.None,
            };

            Factory = SessionFactory.Create(provider, static catalog =>
            {
                catalog.Add<
                    ScopedVoucherPersistence,
                    ScopedVoucher,
                    string,
                    ScopedVoucherSnapshot
                >();
                catalog.AddSubclass<ScopedVoucher, GiftVoucher>();
                catalog.AddSubclass<ScopedVoucher, PromoVoucher>();
            });
        }

        public CapturingBinder Binder { get; } = new();

        public SessionFactory Factory { get; }

        public VoucherWorld WithGift(
            string code,
            Guid tenant,
            decimal amount,
            string recipient,
            int version = 1
        )
        {
            _rows[code] = [code, tenant, amount, version, "gift", recipient, DBNull.Value];

            return this;
        }

        public void AliasRow(string requested, string actual, int version)
        {
            _aliases[requested] = actual;
            _rows[actual][3] = version;
        }

        public void ReplaceWithPromoNullCampaign(
            string code,
            Guid tenant,
            decimal amount,
            int version
        ) => _rows[code] = [code, tenant, amount, version, "promo", DBNull.Value, DBNull.Value];

        private ArrayRowReader Read(DbCommand command)
        {
            var requested = (string)Binder.Values[0];
            var actual = _aliases.GetValueOrDefault(requested, requested);

            Binder.Values.Clear();

            var rows = _rows.TryGetValue(actual, out var row)
                ? new List<object[]> { row }
                : new List<object[]>();

            return new ArrayRowReader(
                ["code", "tenant_id", "amount", "version", "voucher_kind", "recipient", "campaign"],
                rows
            );
        }
    }

    private static ArrayRowReader NewPaymentReader(List<object[]> rows) =>
        new(["id", "amount", "version", "payment_kind", "last_four", "installments", "iban"], rows);

    private sealed class CapturingBinder : IParameterBinder
    {
        public PlaceholderStyle Placeholders => PlaceholderStyle.Positional;

        public List<object> Values { get; } = [];

        public void Add<T>(DbParameterCollection parameters, T value)
            where T : notnull => Values.Add(value);

        public void AddNull<T>(DbParameterCollection parameters)
            where T : notnull { }

        public void AddWithDatabaseType(
            DbParameterCollection parameters,
            string value,
            string databaseType
        ) => Values.Add(value);

        public void AddNullWithDatabaseType(
            DbParameterCollection parameters,
            string databaseType
        ) { }

        public void AddArray<T>(DbParameterCollection parameters, T[] values)
            where T : notnull => Values.Add(values);
    }

    private sealed class ArrayRowReader(string[] names, List<object[]> rows) : DbDataReader
    {
        private int _index = -1;

        public override int FieldCount => names.Length;

        public override bool HasRows => rows.Count > 0;

        public override bool IsClosed => false;

        public override int Depth => 0;

        public override int RecordsAffected => -1;

        public override object this[int ordinal] => rows[_index][ordinal];

        public override object this[string name] => rows[_index][Array.IndexOf(names, name)];

        public override bool Read()
        {
            _index++;

            return _index < rows.Count;
        }

        public override bool NextResult() => false;

        public override bool IsDBNull(int ordinal) => rows[_index][ordinal] is DBNull;

        public override object GetValue(int ordinal) => rows[_index][ordinal];

        public override string GetName(int ordinal) => names[ordinal];

        public override int GetOrdinal(string name) => Array.IndexOf(names, name);

        [return: DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicFields
                | DynamicallyAccessedMemberTypes.PublicProperties
        )]
        public override Type GetFieldType(int ordinal) => typeof(object);

        public override string GetDataTypeName(int ordinal) => "object";

        public override int GetValues(object[] values) => throw new NotSupportedException();

        public override bool GetBoolean(int ordinal) => (bool)rows[_index][ordinal];

        public override byte GetByte(int ordinal) => (byte)rows[_index][ordinal];

        public override long GetBytes(
            int ordinal,
            long dataOffset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => throw new NotSupportedException();

        public override char GetChar(int ordinal) => (char)rows[_index][ordinal];

        public override long GetChars(
            int ordinal,
            long dataOffset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => throw new NotSupportedException();

        public override DateTime GetDateTime(int ordinal) => (DateTime)rows[_index][ordinal];

        public override decimal GetDecimal(int ordinal) => (decimal)rows[_index][ordinal];

        public override double GetDouble(int ordinal) => (double)rows[_index][ordinal];

        public override float GetFloat(int ordinal) => (float)rows[_index][ordinal];

        public override Guid GetGuid(int ordinal) => (Guid)rows[_index][ordinal];

        public override short GetInt16(int ordinal) => (short)rows[_index][ordinal];

        public override int GetInt32(int ordinal) => (int)rows[_index][ordinal];

        public override long GetInt64(int ordinal) => (long)rows[_index][ordinal];

        public override string GetString(int ordinal) => (string)rows[_index][ordinal];

        public override IEnumerator GetEnumerator() => throw new NotSupportedException();
    }
}
