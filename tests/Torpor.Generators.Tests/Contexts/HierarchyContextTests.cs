using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// Session contexts over a table-per-hierarchy mapping (ADR-0034, Slice 7): a repository for the
/// root and for each subtype, what a key-owning collection takes from them, and queries.
/// </summary>
public sealed class HierarchyContextTests
{
    private const string NoCollection = "";

    private static readonly string[] Types =
    [
        "Payment",
        "CardPayment",
        "CreditCardPayment",
        "WirePayment",
    ];

    [Test]
    public async Task TheRootAndEverySubtypeGetARepositoryTypedByTheirOwnClass()
    {
        var run = HierarchyContextHarness.Run(NoCollection, HierarchyContextSources.Ledger);

        await Assert.That(HierarchyContextHarness.Ids(run)).IsEqualTo("");
        await Assert.That(ContextHarness.ErrorsOf(run.Output)).IsEqualTo("");

        foreach (var type in Types)
        {
            var repository = RepositoryOf(run, type);

            await Assert
                .That(repository)
                .Contains($"global::Shop.{type}? Get(global::System.Guid id)");

            await Assert.That(repository).Contains($"void Add(global::Shop.{type} entity)");
            await Assert.That(repository).Contains($"void Delete(global::Shop.{type} entity)");
            await Assert.That(repository).Contains($"Query<global::Shop.{type}>()");

            await Assert
                .That(repository)
                .Contains(
                    $"global::Torpor.Sessions.Associations.Association<global::Shop.{type}> fetch"
                );
        }
    }

    [Test]
    [Arguments(
        "OneToMany<CardPayment>(\"_cards\").Key(\"wallet_id\")",
        "CardPayment,CreditCardPayment"
    )]
    [Arguments("OneToMany<WirePayment>(\"_wires\").Key(\"wallet_id\")", "WirePayment")]
    [Arguments(
        "OneToMany<Payment>(\"_payments\").Key(\"wallet_id\")",
        "Payment,CardPayment,CreditCardPayment,WirePayment"
    )]
    public async Task AKeyOwningCollectionTakesAddFromItsChildAndWhatDerivesFromItOnly(
        string collection,
        string withoutAdd
    )
    {
        var run = HierarchyContextHarness.Run(
            $"{collection}.Cascade(Cascade.All | Cascade.DeleteOrphans);",
            HierarchyContextSources.Ledger
        );

        await Assert.That(ContextHarness.ErrorsOf(run.Output)).IsEqualTo("");

        foreach (var type in Types)
        {
            var add = $"void Add(global::Shop.{type} entity)";
            var repository = RepositoryOf(run, type);

            await Assert.That(repository).Contains($"void Delete(global::Shop.{type} entity)");

            await Assert
                .That(repository.Contains(add))
                .IsEqualTo(!withoutAdd.Split(',').Contains(type));
        }
    }

    /// <summary>A collection that owns the rows of a type owns those of what derives from it.</summary>
    [Test]
    public async Task AnAggregateBelowTheChildOfAnOwningCollectionIsWarnedAboutAndTheOthersAreNot()
    {
        var run = HierarchyContextHarness.Run(
            "OneToMany<CardPayment>(\"_cards\").Key(\"wallet_id\").Cascade(Cascade.All | Cascade.DeleteOrphans);",
            HierarchyContextSources.Ledger
        );

        var warnings = run
            .Run.Diagnostics.Where(diagnostic => diagnostic.Id == "TORP0075")
            .Select(diagnostic => diagnostic.ToString())
            .ToList();

        await Assert.That(warnings.Count).IsEqualTo(2);
        await Assert.That(warnings.All(message => message.Contains("Wallet"))).IsTrue();
        await Assert.That(warnings.Any(message => message.Contains("'WirePayment'"))).IsFalse();
    }

    [Test]
    public async Task ASignatureQueryOfASubtypeFiltersByItsOwnAndByInheritedMembers()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(CardPayment))]
            public sealed partial class Ledger
            {
                public sealed partial class CardPaymentRepository
                {
                    public partial ValueTask<IList<CardPayment>> By(string lastFour, long amount);
                }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).IsEqualTo("");
        await Assert.That(ContextHarness.ErrorsOf(run.Output)).IsEqualTo("");

        var source = ContextHarness.ContextSourceOf(run.Run, "Ledger");

        await Assert.That(source).Contains("Query<global::Shop.CardPayment>()");

        await Assert
            .That(source)
            .Contains("global::Shop.Persistence.CardPaymentColumns.LastFour.Eq(@lastFour)");

        await Assert
            .That(source)
            .Contains("global::Shop.Persistence.CardPaymentColumns.Amount.Eq(@amount)");
    }

    [Test]
    public async Task ASqlQueryNamesTheTableAndTheColumnsOfAHierarchyByTheShapeOfItsRoot()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(WirePayment))]
            public sealed partial class Ledger
            {
                public sealed partial class WirePaymentRepository
                {
                    [Sql("SELECT {w.*} FROM {WirePayment w} WHERE {w.Iban} = :iban AND {w.Amount} > 0")]
                    public partial ValueTask<IList<WirePayment>> ByIban(string iban);
                }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).IsEqualTo("");
        await Assert.That(ContextHarness.ErrorsOf(run.Output)).IsEqualTo("");

        var source = ContextHarness.ContextSourceOf(run.Run, "Ledger");
        const string shape = "global::Shop.Persistence.PaymentPersistence.CriteriaShape";

        await Assert.That(source).Contains($"Table({shape})");
        await Assert.That(source).Contains($"Columns({shape}, \"w\")");
        await Assert.That(source).Contains($"Column({shape}, 2, \"w\")");
        await Assert.That(source).Contains($"Column({shape}, 6, \"w\")");
        await Assert.That(source).Contains("AddEntity<global::Shop.WirePayment>(");
    }

    [Test]
    [Arguments("CardPayment", "SELECT 1 FROM {CardPayment} WHERE {CardPayment.Iban} IS NULL")]
    [Arguments("Payment", "SELECT 1 FROM {Payment} WHERE {Payment.LastFour} IS NULL")]
    public async Task AMemberThatAnotherTypeOfTheHierarchyDeclaresIsUnknown(string type, string sql)
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            $$"""
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof({{type}}))]
            public sealed partial class Ledger
            {
                public sealed partial class {{type}}Repository
                {
                    [Sql("{{sql}}")]
                    public partial ValueTask<long> Count();
                }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).IsEqualTo("TORP0085");
    }

    /// <summary>No row is of it and it is not registered, so a context cannot have its repository.</summary>
    [Test]
    public async Task AnAbstractSubtypeWithNothingBelowItIsNotAMappedAggregate()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(VoucherPayment))]
            public sealed partial class Ledger;
            """,
            """
            public sealed class VoucherPaymentMapping : SubclassMapping<VoucherPayment>
            {
                public VoucherPaymentMapping() { }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).Contains("TORP0073");
    }

    private static string RepositoryOf(ContextRun run, string type) =>
        HierarchyContextHarness.RepositoryOf(run, "Ledger", $"{type}Repository");
}
