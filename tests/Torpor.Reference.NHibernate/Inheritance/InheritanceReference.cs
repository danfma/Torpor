using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;

namespace Torpor.NHibernateReference.Inheritance;

/// <summary>
/// Empirical observations of NHibernate 5.7.1 table-per-hierarchy inheritance behavior for
/// ADR-0034 Slice 0.
/// </summary>
[ClassDataSource<InheritanceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class InheritanceReference(InheritanceDatabase database)
{
    private async Task<(
        Guid AccountId,
        Guid CardId,
        Guid CreditCardId,
        Guid WireId
    )> SeedGraphAsync()
    {
        var accountId = Guid.NewGuid();
        var cardId = Guid.NewGuid();
        var creditCardId = Guid.NewGuid();
        var wireId = Guid.NewGuid();

        using var session = database.Sessions.OpenSession();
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
    public async Task GetOtherSubColdSessionObservation()
    {
        var (_, cardId, _, _) = await SeedGraphAsync();
        var log = new StatementLog();

        using var session = log.Open(database.Sessions);
        try
        {
            var result = session.Get<WirePayment>(cardId);
            Console.WriteLine(
                $"NH-INH Get<WirePayment>(cardId) cold => returned {(result is null ? "null" : result.GetType().Name)}; SQL={string.Join(" | ", log.Statements)}"
            );
        }
        catch (Exception ex)
        {
            Console.WriteLine(
                $"NH-INH Get<WirePayment>(cardId) cold => threw {ex.GetType().FullName}: {ex.Message}; SQL={string.Join(" | ", log.Statements)}"
            );
        }
    }

    [Test]
    public async Task GetOtherSubWarmSessionObservation()
    {
        var (_, cardId, _, _) = await SeedGraphAsync();
        var log = new StatementLog();

        using var session = log.Open(database.Sessions);
        var loaded = session.Get<Payment>(cardId);
        await Assert.That(loaded).IsTypeOf<CardPayment>();

        log.Clear();

        try
        {
            var result = session.Get<WirePayment>(cardId);
            Console.WriteLine(
                $"NH-INH Get<WirePayment>(cardId) warm => returned {(result is null ? "null" : result.GetType().Name)}; SQL={string.Join(" | ", log.Statements)}"
            );
        }
        catch (Exception ex)
        {
            Console.WriteLine(
                $"NH-INH Get<WirePayment>(cardId) warm => threw {ex.GetType().FullName}: {ex.Message}; SQL={string.Join(" | ", log.Statements)}"
            );
        }
    }

    [Test]
    public async Task GetRootThenSubSharesIdentityWithSingleSelect()
    {
        var (_, cardId, _, _) = await SeedGraphAsync();
        var log = new StatementLog();

        using var session = log.Open(database.Sessions);
        var root = session.Get<Payment>(cardId);
        var sub = session.Get<CardPayment>(cardId);

        Console.WriteLine(
            $"NH-INH Get<Payment> then Get<CardPayment> => same={ReferenceEquals(root, sub)}, sqlCount={log.Statements.Count}"
        );

        await Assert.That(ReferenceEquals(root, sub)).IsTrue();
        await Assert.That(log.Statements.Count).IsEqualTo(1);
    }

    [Test]
    public async Task RefreshAfterExternalDiscriminatorChangeObservation()
    {
        var (_, cardId, _, _) = await SeedGraphAsync();

        using var session = database.Sessions.OpenSession();
        var card = session.Get<CardPayment>(cardId);
        await Assert.That(card.LastFour).IsEqualTo("1111");

        await database.ExecuteAsync(
            $"UPDATE {PaymentMapping.PaymentTable} SET {PaymentMapping.DiscriminatorColumn} = 'wire', iban = 'DE00', last_four = NULL WHERE id = $1",
            cardId
        );

        try
        {
            session.Refresh(card);
            Console.WriteLine(
                $"NH-INH Refresh discriminator mismatch => succeeded; runtimeType={card.GetType().Name}, lastFour={card.LastFour ?? "<null>"}, amount={card.Amount}"
            );
        }
        catch (Exception ex)
        {
            Console.WriteLine(
                $"NH-INH Refresh discriminator mismatch => threw {ex.GetType().FullName}: {ex.Message}"
            );
        }
    }

    [Test]
    public async Task AddEntityWrongSubtypeRowObservation()
    {
        var (_, cardId, _, _) = await SeedGraphAsync();
        var log = new StatementLog();

        using var session = log.Open(database.Sessions);

        try
        {
            var rows = session
                .CreateSQLQuery($"SELECT * FROM {PaymentMapping.PaymentTable} WHERE id = :id")
                .AddEntity(typeof(WirePayment))
                .SetParameter("id", cardId)
                .List();

            var summary = string.Join(
                ", ",
                rows.Cast<object?>().Select(r => r?.GetType().Name ?? "null")
            );
            Console.WriteLine(
                $"NH-INH AddEntity<WirePayment> on card row => count={rows.Count}, types=[{summary}]"
            );
        }
        catch (Exception ex)
        {
            Console.WriteLine(
                $"NH-INH AddEntity<WirePayment> on card row => threw {ex.GetType().FullName}: {ex.Message}"
            );
        }
    }

    [Test]
    public async Task QueryLeafConcreteIntermediateAndAbstractIntermediate()
    {
        var (accountId, _, _, _) = await SeedGraphAsync();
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

        Console.WriteLine($"NH-INH Query<Payment> ({all.Count}): {allSql}");
        Console.WriteLine($"NH-INH Query<ElectronicPayment> ({electronic.Count}): {electronicSql}");
        Console.WriteLine($"NH-INH Query<CardPayment> ({cards.Count}): {cardsSql}");
        Console.WriteLine(
            $"NH-INH Query<CreditCardPayment> ({creditCards.Count}): {creditCardsSql}"
        );
        Console.WriteLine($"NH-INH Query<WirePayment> ({wires.Count}): {wiresSql}");

        await Assert.That(all.Count).IsEqualTo(3);
        await Assert.That(electronic.Count).IsEqualTo(3);
        await Assert.That(cards.Count).IsEqualTo(2);
        await Assert.That(creditCards.Count).IsEqualTo(1);
        await Assert.That(wires.Count).IsEqualTo(1);
    }

    [Test]
    public async Task PolymorphicOneToManyLoadsMixedAndSubtypeFilteredBags()
    {
        var (accountId, _, _, _) = await SeedGraphAsync();
        var log = new StatementLog();

        using var session = log.Open(database.Sessions);
        var account = session.Get<Account>(accountId);

        log.Clear();
        var allTypes = account.Payments.Select(p => p.GetType().Name).Order().ToList();
        var allSql = string.Join(" | ", log.Statements);

        log.Clear();
        var cardTypes = account.CardPayments.Select(p => p.GetType().Name).Order().ToList();
        var cardSql = string.Join(" | ", log.Statements);

        Console.WriteLine($"NH-INH OneToMany<Payment> ({string.Join(",", allTypes)}): {allSql}");
        Console.WriteLine(
            $"NH-INH OneToMany<CardPayment> ({string.Join(",", cardTypes)}): {cardSql}"
        );

        await Assert.That(allTypes.Count).IsEqualTo(3);
        await Assert.That(cardTypes.Count).IsEqualTo(2);
    }

    [Test]
    public async Task SchemaExportSubclassColumnNullabilityObservation()
    {
        var nullability = await database.ColumnNullabilityAsync(PaymentMapping.PaymentTable);
        foreach (var (column, isNullable) in nullability)
        {
            Console.WriteLine($"NH-INH schema {column} => is_nullable={isNullable}");
        }

        var forcedDdl = PaymentMapping.GenerateDdl(
            database.ConnectionString,
            forceSubclassNotNull: true
        );
        var createPayments = forcedDdl.FirstOrDefault(s =>
            s.Contains(PaymentMapping.PaymentTable, StringComparison.OrdinalIgnoreCase)
        );
        Console.WriteLine($"NH-INH forced NotNullable(true) DDL: {createPayments}");

        await Assert.That(nullability[PaymentMapping.DiscriminatorColumn]).IsEqualTo("NO");
        await Assert.That(nullability["amount"]).IsEqualTo("NO");
    }
}
