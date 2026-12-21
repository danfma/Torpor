using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;

namespace Torpor.NHibernateReference.Inheritance;

/// <summary>
/// Empirical observations of NHibernate 5.7.1 table-per-hierarchy inheritance behavior for
/// ADR-0034 Slice 0 (both default <c>force=false</c> and <c>force=true</c> discriminators).
/// </summary>
[ClassDataSource<InheritanceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class InheritanceReference(InheritanceDatabase database)
{
    private static async Task<(
        Guid AccountId,
        Guid CardId,
        Guid CreditCardId,
        Guid WireId
    )> SeedGraphAsync(ISessionFactory factory)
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

        await Task.CompletedTask;
        return (accountId, cardId, creditCardId, wireId);
    }

    [Test]
    public async Task GetOtherSubColdSessionDefaultAndForced()
    {
        var (_, defaultCardId, _, _) = await SeedGraphAsync(database.Sessions);
        var defaultLog = new StatementLog();
        using (var session = defaultLog.Open(database.Sessions))
        {
            try
            {
                var result = session.Get<WirePayment>(defaultCardId);
                Console.WriteLine(
                    $"NH-INH Get<WirePayment>(cardId) cold force=false => returned {(result is null ? "null" : result.GetType().Name)}; SQL={string.Join(" | ", defaultLog.Statements)}"
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"NH-INH Get<WirePayment>(cardId) cold force=false => threw {ex.GetType().FullName}: {ex.Message}; SQL={string.Join(" | ", defaultLog.Statements)}"
                );
            }
        }

        var (_, forcedCardId, _, _) = await SeedGraphAsync(database.ForcedSessions);
        var forcedLog = new StatementLog();
        using (var session = forcedLog.Open(database.ForcedSessions))
        {
            var result = session.Get<WirePayment>(forcedCardId);
            await Assert.That(result).IsNull();
            await Assert.That(forcedLog.Statements.Single()).Contains("payment_kind='wire'");
        }
    }

    [Test]
    public async Task GetOtherSubWarmSessionDefaultAndForced()
    {
        var (_, defaultCardId, _, _) = await SeedGraphAsync(database.Sessions);
        var defaultLog = new StatementLog();
        using (var session = defaultLog.Open(database.Sessions))
        {
            var loaded = session.Get<Payment>(defaultCardId);
            await Assert.That(loaded).IsTypeOf<CardPayment>();
            defaultLog.Clear();

            try
            {
                var result = session.Get<WirePayment>(defaultCardId);
                Console.WriteLine(
                    $"NH-INH Get<WirePayment>(cardId) warm force=false => returned {(result is null ? "null" : result.GetType().Name)}; SQL={string.Join(" | ", defaultLog.Statements)}"
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"NH-INH Get<WirePayment>(cardId) warm force=false => threw {ex.GetType().FullName}: {ex.Message}; SQL={string.Join(" | ", defaultLog.Statements)}"
                );
            }
        }

        var (_, forcedCardId, _, _) = await SeedGraphAsync(database.ForcedSessions);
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
        var (_, cardId, _, _) = await SeedGraphAsync(database.Sessions);
        var log = new StatementLog();

        using var session = log.Open(database.Sessions);
        var root = session.Get<Payment>(cardId);
        var sub = session.Get<CardPayment>(cardId);

        await Assert.That(ReferenceEquals(root, sub)).IsTrue();
        await Assert.That(log.Statements.Count).IsEqualTo(1);
    }

    [Test]
    public async Task RefreshAfterExternalDiscriminatorChangeDefaultAndForced()
    {
        var (_, defaultCardId, _, _) = await SeedGraphAsync(database.Sessions);
        var defaultLog = new StatementLog();
        using (var session = defaultLog.Open(database.Sessions))
        {
            var card = session.Get<CardPayment>(defaultCardId);
            await database.ExecuteAsync(
                $"UPDATE {PaymentVariant.Default.PaymentTable} SET {PaymentMapping.DiscriminatorColumn} = 'wire', iban = 'DE00', last_four = NULL, amount = 99 WHERE id = $1",
                defaultCardId
            );

            defaultLog.Clear();
            try
            {
                session.Refresh(card);
                Console.WriteLine(
                    $"NH-INH Refresh mismatch force=false => succeeded; runtimeType={card.GetType().Name}, lastFour={card.LastFour ?? "<null>"}, amount={card.Amount}; SQL={string.Join(" | ", defaultLog.Statements)}"
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"NH-INH Refresh mismatch force=false => threw {ex.GetType().FullName}: {ex.Message}; SQL={string.Join(" | ", defaultLog.Statements)}"
                );
            }
        }

        var (_, forcedCardId, _, _) = await SeedGraphAsync(database.ForcedSessions);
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
            Console.WriteLine(
                $"NH-INH Refresh mismatch force=true => succeeded; runtimeType={card.GetType().Name}, lastFour={card.LastFour ?? "<null>"}, amount={card.Amount}; SQL={string.Join(" | ", forcedLog.Statements)}"
            );
            await Assert.That(card.LastFour).IsEqualTo("1111");
            await Assert.That(card.Amount).IsEqualTo(10m);
        }
    }

    [Test]
    public async Task AddEntityWrongSubtypeRowDefaultAndForced()
    {
        var (_, defaultCardId, _, _) = await SeedGraphAsync(database.Sessions);
        var defaultLog = new StatementLog();
        using (var session = defaultLog.Open(database.Sessions))
        {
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
                    $"NH-INH AddEntity<WirePayment> on card row force=false => count={rows.Count}, type={first.GetType().Name}, iban={first.Iban ?? "<null>"}, amount={first.Amount}"
                );
            }
            catch (Exception ex)
            {
                Console.WriteLine(
                    $"NH-INH AddEntity<WirePayment> on card row force=false => threw {ex.GetType().FullName}: {ex.Message}"
                );
            }
        }

        var (_, forcedCardId, _, _) = await SeedGraphAsync(database.ForcedSessions);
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
        }
    }

    [Test]
    public async Task QueryLeafConcreteIntermediateAndAbstractIntermediate()
    {
        var (accountId, _, _, _) = await SeedGraphAsync(database.Sessions);
        var log = new StatementLog();

        using var session = log.Open(database.Sessions);

        log.Clear();
        var all = session.Query<Payment>().Where(p => p.Account!.Id == accountId).ToList();
        var allSql = string.Join(" | ", log.Statements);

        log.Clear();
        var electronic = session
            .Query<ElectronicPayment>()
            .Where(p => p.Account!.Id == accountId)
            .ToList();
        var electronicSql = string.Join(" | ", log.Statements);

        log.Clear();
        var cards = session.Query<CardPayment>().Where(p => p.Account!.Id == accountId).ToList();
        var cardsSql = string.Join(" | ", log.Statements);

        log.Clear();
        var creditCards = session
            .Query<CreditCardPayment>()
            .Where(p => p.Account!.Id == accountId)
            .ToList();
        var creditCardsSql = string.Join(" | ", log.Statements);

        log.Clear();
        var wires = session.Query<WirePayment>().Where(p => p.Account!.Id == accountId).ToList();
        var wiresSql = string.Join(" | ", log.Statements);

        Console.WriteLine($"NH-INH Query<Payment> force=false ({all.Count}): {allSql}");
        Console.WriteLine(
            $"NH-INH Query<ElectronicPayment> force=false ({electronic.Count}): {electronicSql}"
        );
        Console.WriteLine($"NH-INH Query<CardPayment> force=false ({cards.Count}): {cardsSql}");
        Console.WriteLine(
            $"NH-INH Query<CreditCardPayment> force=false ({creditCards.Count}): {creditCardsSql}"
        );
        Console.WriteLine($"NH-INH Query<WirePayment> force=false ({wires.Count}): {wiresSql}");

        await Assert.That(all.Count).IsEqualTo(3);
        await Assert.That(electronic.Count).IsEqualTo(3);
        await Assert.That(cards.Count).IsEqualTo(2);
        await Assert.That(creditCards.Count).IsEqualTo(1);
        await Assert.That(wires.Count).IsEqualTo(1);
        await Assert.That(cardsSql).Contains("in ('card', 'credit_card')");
        await Assert.That(creditCardsSql).Contains("payment_kind='credit_card'");
        await Assert.That(wiresSql).Contains("payment_kind='wire'");
    }

    [Test]
    public async Task PolymorphicOneToManyLoadsMixedAndSubtypeFilteredBags()
    {
        var (accountId, _, _, _) = await SeedGraphAsync(database.Sessions);
        var log = new StatementLog();

        using var session = log.Open(database.Sessions);
        var account = session.Get<Account>(accountId);

        log.Clear();
        var allTypes = account.Payments.Select(p => p.GetType().Name).Order().ToList();
        var allSql = string.Join(" | ", log.Statements);

        log.Clear();
        var cardTypes = account.CardPayments.Select(p => p.GetType().Name).Order().ToList();
        var cardSql = string.Join(" | ", log.Statements);

        Console.WriteLine(
            $"NH-INH OneToMany<Payment> force=false ({string.Join(",", allTypes)}): {allSql}"
        );
        Console.WriteLine(
            $"NH-INH OneToMany<CardPayment> force=false ({string.Join(",", cardTypes)}): {cardSql}"
        );

        await Assert.That(allTypes.Count).IsEqualTo(3);
        await Assert.That(cardTypes.Count).IsEqualTo(2);
        await Assert.That(cardSql).Contains("in ('card', 'credit_card')");
    }

    [Test]
    public async Task SchemaExportSubclassColumnNullability()
    {
        var defaultNullability = await database.ColumnNullabilityAsync(
            PaymentVariant.Default.PaymentTable
        );
        var forcedNullability = await database.ColumnNullabilityAsync(
            PaymentVariant.ForcedNotNull.PaymentTable
        );

        foreach (var (column, isNullable) in forcedNullability)
        {
            Console.WriteLine($"NH-INH forcedNotNull schema {column} => is_nullable={isNullable}");
        }

        await Assert.That(defaultNullability[PaymentMapping.DiscriminatorColumn]).IsEqualTo("NO");
        await Assert.That(defaultNullability["amount"]).IsEqualTo("NO");
        await Assert.That(defaultNullability["provider"]).IsEqualTo("YES");
        await Assert.That(defaultNullability["last_four"]).IsEqualTo("YES");
        await Assert.That(defaultNullability["installments"]).IsEqualTo("YES");
        await Assert.That(defaultNullability["iban"]).IsEqualTo("YES");
    }
}
