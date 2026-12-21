using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;
using TUnit.Assertions.Enums;

namespace Torpor.NHibernateReference.Inheritance;

/// <summary>
/// Pins observed NHibernate 5.7.1 table-per-hierarchy inheritance behavior for ADR-0034 Slice 0
/// (both default <c>force=false</c> and <c>force=true</c> discriminators).
/// </summary>
[ClassDataSource<InheritanceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class InheritanceReference(InheritanceDatabase database)
{
    [Test]
    public async Task GetOtherSubColdSessionReturnsNullWithDiscriminatorFilter()
    {
        var (_, defaultCardId, _, _) = SeedGraph(database.Sessions);
        var defaultLog = new StatementLog();

        using (var session = defaultLog.Open(database.Sessions))
        {
            var result = session.Get<WirePayment>(defaultCardId);

            await Assert.That(result).IsNull();
            await Assert.That(defaultLog.Statements.Single()).Contains("payment_kind='wire'");
        }

        var (_, forcedCardId, _, _) = SeedGraph(database.ForcedSessions);
        var forcedLog = new StatementLog();

        using (var session = forcedLog.Open(database.ForcedSessions))
        {
            var result = session.Get<WirePayment>(forcedCardId);

            await Assert.That(result).IsNull();
            await Assert.That(forcedLog.Statements.Single()).Contains("payment_kind='wire'");
        }
    }

    [Test]
    public async Task GetOtherSubWarmSessionReturnsNullWithoutSql()
    {
        var (_, defaultCardId, _, _) = SeedGraph(database.Sessions);
        var defaultLog = new StatementLog();

        using (var session = defaultLog.Open(database.Sessions))
        {
            var loaded = session.Get<Payment>(defaultCardId);

            await Assert.That(loaded).IsTypeOf<CardPayment>();
            defaultLog.Clear();

            var result = session.Get<WirePayment>(defaultCardId);

            await Assert.That(result).IsNull();
            await Assert.That(defaultLog.Statements).IsEmpty();
        }

        var (_, forcedCardId, _, _) = SeedGraph(database.ForcedSessions);
        var forcedLog = new StatementLog();

        using (var session = forcedLog.Open(database.ForcedSessions))
        {
            var loaded = session.Get<Payment>(forcedCardId);

            await Assert.That(loaded).IsTypeOf<CardPayment>();
            forcedLog.Clear();

            var result = session.Get<WirePayment>(forcedCardId);

            await Assert.That(result).IsNull();
            await Assert.That(forcedLog.Statements).IsEmpty();
        }
    }

    [Test]
    public async Task GetRootThenSubSharesIdentityWithSingleSelect()
    {
        var (_, cardId, _, _) = SeedGraph(database.Sessions);
        var log = new StatementLog();

        using var session = log.Open(database.Sessions);
        var root = session.Get<Payment>(cardId);
        var sub = session.Get<CardPayment>(cardId);

        await Assert.That(ReferenceEquals(root, sub)).IsTrue();
        await Assert.That(log.Statements.Count).IsEqualTo(1);
    }

    [Test]
    public async Task RefreshAfterExternalDiscriminatorChangeLeavesInstanceUnchanged()
    {
        var (_, defaultCardId, _, _) = SeedGraph(database.Sessions);
        var defaultLog = new StatementLog();

        using (var session = defaultLog.Open(database.Sessions))
        {
            var card = session.Get<CardPayment>(defaultCardId);

            await database.ExecuteAsync(
                $"UPDATE {PaymentVariant.Default.PaymentTable} SET {PaymentMapping.DiscriminatorColumn} = 'wire', iban = 'DE00', last_four = NULL, amount = 99 WHERE id = $1",
                defaultCardId
            );

            defaultLog.Clear();
            session.Refresh(card);

            await Assert
                .That(defaultLog.Statements.Single())
                .Contains("payment_kind in ('card', 'credit_card')");
            await Assert.That(card.LastFour).IsEqualTo("1111");
            await Assert.That(card.Amount).IsEqualTo(10m);
        }

        var (_, forcedCardId, _, _) = SeedGraph(database.ForcedSessions);
        var forcedLog = new StatementLog();

        using (var session = forcedLog.Open(database.ForcedSessions))
        {
            var card = session.Get<CardPayment>(forcedCardId);

            await database.ExecuteAsync(
                $"UPDATE {PaymentVariant.Forced.PaymentTable} SET {PaymentMapping.DiscriminatorColumn} = 'wire', iban = 'DE00', last_four = NULL, amount = 99 WHERE id = $1",
                forcedCardId
            );

            forcedLog.Clear();
            session.Refresh(card);

            await Assert
                .That(forcedLog.Statements.Single())
                .Contains("payment_kind in ('card', 'credit_card')");
            await Assert.That(card.LastFour).IsEqualTo("1111");
            await Assert.That(card.Amount).IsEqualTo(10m);
        }
    }

    [Test]
    public async Task AddEntityWrongSubtypeRowHydratesRequestedSubtypeWhenCold()
    {
        var (_, defaultCardId, _, _) = SeedGraph(database.Sessions);

        using (var session = database.Sessions.OpenSession())
        {
            var rows = session
                .CreateSQLQuery(
                    $"SELECT * FROM {PaymentVariant.Default.PaymentTable} WHERE id = :id"
                )
                .AddEntity(typeof(WirePayment))
                .SetParameter("id", defaultCardId)
                .List<WirePayment>();

            var first = rows.Single();

            await Assert.That(first).IsTypeOf<WirePayment>();
            await Assert.That(first.Iban).IsNull();
            await Assert.That(first.Amount).IsEqualTo(10m);
        }

        var (_, forcedCardId, _, _) = SeedGraph(database.ForcedSessions);

        using (var session = database.ForcedSessions.OpenSession())
        {
            var rows = session
                .CreateSQLQuery(
                    $"SELECT * FROM {PaymentVariant.Forced.PaymentTable} WHERE id = :id"
                )
                .AddEntity(typeof(WirePayment))
                .SetParameter("id", forcedCardId)
                .List<WirePayment>();

            var first = rows.Single();

            await Assert.That(first).IsTypeOf<WirePayment>();
            await Assert.That(first.Iban).IsNull();
            await Assert.That(first.Amount).IsEqualTo(10m);
        }
    }

    [Test]
    public async Task AddEntityWrongSubtypeRowWarmSessionObservation()
    {
        var (_, defaultCardId, _, _) = SeedGraph(database.Sessions);

        using (var session = database.Sessions.OpenSession())
        {
            var loaded = session.Get<Payment>(defaultCardId);

            await Assert.That(loaded).IsTypeOf<CardPayment>();

            try
            {
                var rows = session
                    .CreateSQLQuery(
                        $"SELECT * FROM {PaymentVariant.Default.PaymentTable} WHERE id = :id"
                    )
                    .AddEntity(typeof(WirePayment))
                    .SetParameter("id", defaultCardId)
                    .List<WirePayment>();

                var first = rows.Single();

                Console.WriteLine(
                    $"NH-INH AddEntity<WirePayment> warm force=false => count={rows.Count}, type={first.GetType().Name}, same={ReferenceEquals(loaded, first)}"
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"NH-INH AddEntity<WirePayment> warm force=false => threw {ex.GetType().FullName}: {ex.Message}"
                );
            }
        }

        var (_, forcedCardId, _, _) = SeedGraph(database.ForcedSessions);

        using (var session = database.ForcedSessions.OpenSession())
        {
            var loaded = session.Get<Payment>(forcedCardId);

            await Assert.That(loaded).IsTypeOf<CardPayment>();

            try
            {
                var rows = session
                    .CreateSQLQuery(
                        $"SELECT * FROM {PaymentVariant.Forced.PaymentTable} WHERE id = :id"
                    )
                    .AddEntity(typeof(WirePayment))
                    .SetParameter("id", forcedCardId)
                    .List<WirePayment>();

                var first = rows.Single();

                Console.WriteLine(
                    $"NH-INH AddEntity<WirePayment> warm force=true => count={rows.Count}, type={first.GetType().Name}, same={ReferenceEquals(loaded, first)}"
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"NH-INH AddEntity<WirePayment> warm force=true => threw {ex.GetType().FullName}: {ex.Message}"
                );
            }
        }
    }

    [Test]
    public async Task QueryLeafConcreteIntermediateAndAbstractIntermediate()
    {
        var (accountId, _, _, _) = SeedGraph(database.Sessions);
        var log = new StatementLog();

        using var session = log.Open(database.Sessions);

        log.Clear();
        var all = session.Query<Payment>().Where(p => p.Account!.Id == accountId).ToList();
        var allWhere = WhereClauseFor(log, PaymentVariant.Default.PaymentTable);

        log.Clear();

        var electronic = session
            .Query<ElectronicPayment>()
            .Where(p => p.Account!.Id == accountId)
            .ToList();

        var electronicWhere = WhereClauseFor(log, PaymentVariant.Default.PaymentTable);

        log.Clear();
        var cards = session.Query<CardPayment>().Where(p => p.Account!.Id == accountId).ToList();
        var cardsWhere = WhereClauseFor(log, PaymentVariant.Default.PaymentTable);

        log.Clear();

        var creditCards = session
            .Query<CreditCardPayment>()
            .Where(p => p.Account!.Id == accountId)
            .ToList();

        var creditCardsWhere = WhereClauseFor(log, PaymentVariant.Default.PaymentTable);

        log.Clear();
        var wires = session.Query<WirePayment>().Where(p => p.Account!.Id == accountId).ToList();
        var wiresWhere = WhereClauseFor(log, PaymentVariant.Default.PaymentTable);

        await Assert.That(all.Count).IsEqualTo(3);
        await Assert.That(electronic.Count).IsEqualTo(3);
        await Assert.That(cards.Count).IsEqualTo(2);
        await Assert.That(creditCards.Count).IsEqualTo(1);
        await Assert.That(wires.Count).IsEqualTo(1);
        await Assert.That(allWhere).DoesNotContain("payment_kind");
        await Assert.That(electronicWhere).Contains("in ('credit_card', 'card', 'wire')");
        await Assert.That(cardsWhere).Contains("in ('card', 'credit_card')");
        await Assert.That(creditCardsWhere).Contains("payment_kind='credit_card'");
        await Assert.That(wiresWhere).Contains("payment_kind='wire'");
    }

    [Test]
    public async Task PolymorphicOneToManyRequiresForceTrueToFilterSubtypeBag()
    {
        // With NHibernate's default force=false, the subtype bag omits the discriminator filter
        // and hits WrongClassException when a sibling subtype row is already tracked.
        var (defaultAccountId, _, _, _) = SeedGraph(database.Sessions);
        var defaultLog = new StatementLog();

        using (var session = defaultLog.Open(database.Sessions))
        {
            var account = session.Get<Account>(defaultAccountId);

            await Assert.That(account.Payments.Count).IsEqualTo(3);
            defaultLog.Clear();

            Assert.Throws<WrongClassException>(() => _ = account.CardPayments.Count);

            var cardWhere = WhereClauseFor(defaultLog, PaymentVariant.Default.PaymentTable);

            await Assert.That(cardWhere).DoesNotContain("payment_kind");
        }

        // With force=true, both mixed root and subtype-filtered bags load cleanly.
        var (forcedAccountId, _, _, _) = SeedGraph(database.ForcedSessions);
        var forcedLog = new StatementLog();

        using (var session = forcedLog.Open(database.ForcedSessions))
        {
            var account = session.Get<Account>(forcedAccountId);

            forcedLog.Clear();
            var allTypes = account.Payments.Select(p => p.GetType().Name).Order().ToList();
            var allWhere = WhereClauseFor(forcedLog, PaymentVariant.Forced.PaymentTable);

            forcedLog.Clear();
            var cardTypes = account.CardPayments.Select(p => p.GetType().Name).Order().ToList();
            var cardWhere = WhereClauseFor(forcedLog, PaymentVariant.Forced.PaymentTable);

            await Assert
                .That(allTypes)
                .IsEquivalentTo(
                    ["CardPayment", "CreditCardPayment", "WirePayment"],
                    CollectionOrdering.Matching
                );
            await Assert
                .That(cardTypes)
                .IsEquivalentTo(["CardPayment", "CreditCardPayment"], CollectionOrdering.Matching);
            await Assert.That(allWhere).Contains("in ('credit_card', 'card', 'wire')");
            await Assert.That(cardWhere).Contains("in ('card', 'credit_card')");
        }
    }

    [Test]
    public async Task SchemaExportSubclassColumnNullability()
    {
        var defaultNullability = await database.ColumnNullabilityAsync(
            PaymentVariant.Default.PaymentTable
        );

        var forcedNullability = await database.ColumnNullabilityAsync(
            PaymentVariant.SubclassNotNull.PaymentTable
        );

        await Assert.That(defaultNullability[PaymentMapping.DiscriminatorColumn]).IsEqualTo("NO");
        await Assert.That(defaultNullability["amount"]).IsEqualTo("NO");
        await Assert.That(defaultNullability["provider"]).IsEqualTo("YES");
        await Assert.That(defaultNullability["last_four"]).IsEqualTo("YES");
        await Assert.That(defaultNullability["installments"]).IsEqualTo("YES");
        await Assert.That(defaultNullability["iban"]).IsEqualTo("YES");

        // Explicit NotNullable(true) on subclass properties is NOT suppressed by SchemaExport.
        await Assert.That(forcedNullability["provider"]).IsEqualTo("NO");
        await Assert.That(forcedNullability["last_four"]).IsEqualTo("NO");
        await Assert.That(forcedNullability["installments"]).IsEqualTo("NO");
        await Assert.That(forcedNullability["iban"]).IsEqualTo("NO");
    }

    private static string WhereClauseFor(StatementLog log, string table)
    {
        var select = log.Statements.Single(sql =>
            sql.StartsWith("select", StringComparison.Ordinal)
            && sql.Contains($"from {table} ", StringComparison.Ordinal)
        );

        return select.Split(" where ", 2)[1];
    }

    private static (Guid AccountId, Guid CardId, Guid CreditCardId, Guid WireId) SeedGraph(
        ISessionFactory factory
    )
    {
        var accountId = Guid.NewGuid();
        var cardId = Guid.NewGuid();
        var creditCardId = Guid.NewGuid();
        var wireId = Guid.NewGuid();

        using var session = factory.OpenSession();
        using var tx = session.BeginTransaction();

        var account = new Account { Id = accountId, Name = "Main" };

        session.Save(account);

        session.Save(
            new CardPayment
            {
                Id = cardId,
                Account = account,
                Amount = 10m,
                Provider = "Visa",
                LastFour = "1111",
            }
        );

        session.Save(
            new CreditCardPayment
            {
                Id = creditCardId,
                Account = account,
                Amount = 25m,
                Provider = "Mastercard",
                LastFour = "2222",
                Installments = 3,
            }
        );

        session.Save(
            new WirePayment
            {
                Id = wireId,
                Account = account,
                Amount = 50m,
                Provider = "SEPA",
                Iban = "DE89370400440532013000",
            }
        );

        tx.Commit();

        return (accountId, cardId, creditCardId, wireId);
    }
}
