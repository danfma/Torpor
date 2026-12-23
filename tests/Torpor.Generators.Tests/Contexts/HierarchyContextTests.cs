using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Contexts;
using TUnit.Assertions.Enums;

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

        var diagnostic = run.Run.Diagnostics.Single(diagnostic => diagnostic.Id == "TORP0073");

        await Assert.That(diagnostic.ToString()).Contains("with no concrete type below it");
        await Assert.That(diagnostic.ToString()).DoesNotContain("ClassMapping");
    }

    /// <summary>Compiled, such a query would throw every time it ran, for no row is of its type.</summary>
    [Test]
    [Arguments("ValueTask<IList<VoucherPayment>>", "Payment")]
    [Arguments("ValueTask<VoucherPayment>", "Payment")]
    [Arguments("ValueTask<VoucherPayment?>", "Payment")]
    [Arguments("ValueTask<IList<VoucherPayment>>", "Wallet")]
    public async Task ASqlQueryThatReturnsATypeNoRowCanBeOfIsRefused(
        string result,
        string aggregate
    )
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            $$"""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof({{aggregate}}))]
            public sealed partial class Ledger
            {
                public sealed partial class {{aggregate}}Repository
                {
                    [Sql("SELECT 1")]
                    public partial {{result}} Vouchers();
                }
            }
            """,
            """
            public sealed class VoucherPaymentMapping : SubclassMapping<VoucherPayment>
            {
                public VoucherPaymentMapping() { }
            }
            """
        );

        var errors = run
            .Run.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToList();

        await Assert
            .That(errors.Select(error => error.Id))
            .IsEquivalentTo(["TORP0078"], CollectionOrdering.Any);

        await Assert.That(errors.Single().ToString()).Contains("no row can be of 'VoucherPayment'");
    }

    /// <summary>The advice of TORP0079, to use that type's repository, could not be followed.</summary>
    [Test]
    public async Task ASignatureQueryThatReturnsATypeNoRowCanBeOfIsRefusedForThat()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(Payment))]
            public sealed partial class Ledger
            {
                public sealed partial class PaymentRepository
                {
                    public partial ValueTask<IList<VoucherPayment>> ByAmount(long amount);
                }
            }
            """,
            """
            public sealed class VoucherPaymentMapping : SubclassMapping<VoucherPayment>
            {
                public VoucherPaymentMapping() { }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).Contains("TORP0078");
        await Assert.That(HierarchyContextHarness.Ids(run)).DoesNotContain("TORP0079");
    }

    /// <summary>It has no entity, so a text cannot name it, though it has a mapping.</summary>
    [Test]
    public async Task ASqlTextCannotNameATypeNoRowCanBeOf()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(Payment))]
            public sealed partial class Ledger
            {
                public sealed partial class PaymentRepository
                {
                    [Sql("SELECT count(*) FROM {VoucherPayment}")]
                    public partial ValueTask<long> Count();
                }
            }
            """,
            """
            public sealed class VoucherPaymentMapping : SubclassMapping<VoucherPayment>
            {
                public VoucherPaymentMapping() { }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).Contains("TORP0084");
    }

    /// <summary>The namespace of the columns and the visibility are the subtype's, not the root's.</summary>
    [Test]
    public async Task ASubtypeMappedElsewhereNamesItsOwnColumnsClass()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            namespace Shop
            {
                public sealed class GiftPayment : Payment
                {
                    private long _value;
                }
            }

            namespace Other.Mappings
            {
                using Shop;
                using Torpor.Mapping;

                public sealed class GiftPaymentMapping : SubclassMapping<GiftPayment>
                {
                    public GiftPaymentMapping()
                    {
                        DiscriminatorValue("gift");
                        Field<long>("_value");
                    }
                }
            }

            namespace Shop.Persistence
            {
                using System.Collections.Generic;
                using System.Threading.Tasks;
                using Torpor.Contexts;

                [Aggregate(typeof(GiftPayment))]
                public sealed partial class Ledger
                {
                    public sealed partial class GiftPaymentRepository
                    {
                        public partial ValueTask<IList<GiftPayment>> By(long value);
                    }
                }
            }
            """
        );

        await Assert.That(ContextHarness.ErrorsOf(run.Output)).IsEqualTo("");

        await Assert
            .That(ContextHarness.ContextSourceOf(run.Run, "Ledger"))
            .Contains("global::Other.Mappings.GiftPaymentColumns.Value.Eq(@value)");
    }

    /// <summary>A context of one subtype still knows the components its siblings map.</summary>
    [Test]
    public async Task AComponentOfASiblingCannotBeBoundInASqlQueryOfASubtype()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(CardPayment))]
            public sealed partial class Ledger
            {
                public sealed partial class CardPaymentRepository
                {
                    [Sql("SELECT count(*) FROM {CardPayment} WHERE 1 = :fee")]
                    public partial ValueTask<long> Of(Fee fee);
                }
            }
            """,
            wire: "Component<Fee>(\"_fee\", fee => fee.Property(value => value.Cents));"
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).Contains("TORP0088");
    }

    /// <summary>The version is the root's, so a subtype has one to refresh by.</summary>
    [Test]
    public async Task ASqlQueryOfASubtypeMayRefreshByVersion()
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
                    [Sql("SELECT {w.*} FROM {WirePayment w}", RefreshEntity = Torpor.Sessions.EntityRefresh.Version)]
                    public partial ValueTask<IList<WirePayment>> Reload();
                }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).IsEqualTo("");
        await Assert.That(ContextHarness.ErrorsOf(run.Output)).IsEqualTo("");
    }

    [Test]
    public async Task APublicRepositoryPartOfAnInternalSubtypeIsRefused()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            namespace Shop
            {
                internal sealed class GiftPayment : Payment { }
            }

            namespace Shop.Persistence
            {
                using System.Threading.Tasks;
                using Torpor.Contexts;
                using Torpor.Mapping;

                internal sealed class GiftPaymentMapping : SubclassMapping<GiftPayment>
                {
                    public GiftPaymentMapping()
                    {
                        DiscriminatorValue("gift");
                    }
                }

                [Aggregate(typeof(GiftPayment))]
                public sealed partial class Ledger
                {
                    public sealed partial class GiftPaymentRepository
                    {
                        public partial ValueTask<long> ByAmount(long amount);
                    }
                }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).Contains("TORP0098");
    }

    [Test]
    public async Task ACollectionThatASubtypeDeclaresOwnsItsChildren()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(Refund))]
            public sealed partial class Ledger;
            """,
            card: "OneToMany<Refund>(\"_refunds\").Key(\"card_id\").Cascade(Cascade.All | Cascade.DeleteOrphans);"
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).IsEqualTo("TORP0075");

        await Assert.That(run.Run.Diagnostics.Single().ToString()).Contains("CardPayment.Refunds");

        await Assert
            .That(HierarchyContextHarness.RepositoryOf(run, "Ledger", "RefundRepository"))
            .DoesNotContain("void Add(");
    }

    /// <summary>No persistence or columns class is generated for any of its types.</summary>
    [Test]
    [Arguments("Payment")]
    [Arguments("CardPayment")]
    public async Task AHierarchyThatLostASubtypeGivesNoRepositoryThatNamesWhatIsNotGenerated(
        string type
    )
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
                    public partial ValueTask<long> ByAmount(long amount);

                    [Sql("SELECT count(*) FROM {{{type}}}")]
                    public partial ValueTask<long> Count();
                }
            }
            """,
            """
            public sealed class Voucher : SubclassMapping<VoucherPayment>
            {
                public Voucher() { }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).Contains("TORP0011");

        var source = ContextHarness.ContextSourceOf(run.Run, "Ledger");

        await Assert.That(source).DoesNotContain($"{type}Columns");
        await Assert.That(source).DoesNotContain("PaymentPersistence");

        // Nothing is generated to implement the two methods, and nothing else fails to compile.
        var errors = ContextHarness
            .ErrorsOf(run.Output)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);

        await Assert.That(errors.Length).IsEqualTo(2);
        await Assert.That(errors.All(error => error.Contains("error CS8795"))).IsTrue();
    }

    /// <summary>What a sibling declares is no part of the repository of a subtype.</summary>
    [Test]
    [Arguments("Field<string>(\"_iban\");", "", "Unchanged")]
    [Arguments(
        "Field<string>(\"_iban\");",
        "Field<string>(\"_iban\"); Component<Fee>(\"_fee\", fee => fee.Property(value => value.Cents));",
        "Unchanged"
    )]
    [Arguments("Field<string>(\"_lastFour\").Column(\"last_four\");", "", "Modified")]
    [Arguments("Field<long>(\"_amount\");", "", "Modified")]
    public async Task OnlyAnEditOfWhatASubtypeHasChangesWhatItsContextSelects(
        string before,
        string after,
        string reason
    )
    {
        const string context = """
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(CardPayment))]
            public sealed partial class Ledger;
            """;

        var mappings = HierarchyContextSources.MappingsWith(NoCollection);
        var original = HierarchyContextHarness.Compilation(mappings, context);

        var result = ContextHarness.RunAfterEdit(
            original,
            ContextHarness.WithFile(original, 0, mappings.Replace(before, after))
        );

        await Assert.That(mappings).Contains(before);

        await Assert
            .That(ContextHarness.ReasonsOf(result, ContextPipeline.SelectStep, "Ledger"))
            .IsEqualTo(reason);
    }

    [Test]
    public async Task ASimpleNameThatAFlatEntityAndASubtypeShareIsAmbiguousInASqlText()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            namespace Other
            {
                using System;
                using Torpor.Mapping;

                public sealed class WirePayment
                {
                    private Guid _id;
                }

                public sealed class WirePaymentMapping : ClassMapping<WirePayment>
                {
                    public WirePaymentMapping()
                    {
                        Table("other_wires");
                        Id<Guid>("_id");
                    }
                }
            }

            namespace Shop.Persistence
            {
                using System.Threading.Tasks;
                using Torpor.Contexts;

                [Aggregate(typeof(Payment))]
                public sealed partial class Ledger
                {
                    public sealed partial class PaymentRepository
                    {
                        [Sql("SELECT count(*) FROM {WirePayment}")]
                        public partial ValueTask<long> Count();
                    }
                }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).IsEqualTo("TORP0084");

        await Assert
            .That(run.Run.Diagnostics.Single().ToString())
            .Contains("names more than one mapped entity");
    }

    [Test]
    [Arguments("public partial ValueTask<IList<CardPayment>> Cards();", "")]
    [Arguments("public partial ValueTask<long> Of(CardPayment payment);", "TORP0088")]
    [Arguments("public partial ValueTask<long> Of(VoucherPayment payment);", "TORP0088")]
    public async Task ASqlQueryOfAnotherRepositoryTreatsAHierarchyTypeAsAnyEntity(
        string method,
        string expected
    )
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            $$"""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(Wallet))]
            public sealed partial class Ledger
            {
                public sealed partial class WalletRepository
                {
                    [Sql("SELECT 1")]
                    {{method}}
                }
            }
            """,
            """
            public sealed class VoucherPaymentMapping : SubclassMapping<VoucherPayment>
            {
                public VoucherPaymentMapping() { }
            }
            """
        );

        var errors = run
            .Run.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.Id);

        await Assert.That(string.Join(",", errors)).IsEqualTo(expected);
    }

    [Test]
    public async Task ASignatureQueryThatReturnsAnotherTypeOfTheHierarchyIsRefused()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(Payment))]
            public sealed partial class Ledger
            {
                public sealed partial class PaymentRepository
                {
                    public partial ValueTask<IList<CardPayment>> ByAmount(long amount);
                }
            }
            """
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).IsEqualTo("TORP0079");
    }

    /// <summary>A <c>[Query]</c> of a subtype knows the collections of the classes above it.</summary>
    [Test]
    public async Task AQueryOfASubtypeThatReadsAnInheritedCollectionSaysSo()
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            """
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            [Aggregate(typeof(CreditCardPayment))]
            public sealed partial class Ledger
            {
                public partial class CreditCardPaymentRepository
                {
                    [Query("from p in CreditCardPayments where p.Refunds == null select p")]
                    public partial ValueTask<IList<CreditCardPayment>> Refunded();
                }
            }
            """,
            card: "OneToMany<Refund>(\"_refunds\").Key(\"card_id\").Cascade(Cascade.All | Cascade.DeleteOrphans);"
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).IsEqualTo("TORP0092");

        await Assert.That(run.Run.Diagnostics.Single().ToString()).Contains("reads a collection");
    }

    private static string RepositoryOf(ContextRun run, string type) =>
        HierarchyContextHarness.RepositoryOf(run, "Ledger", $"{type}Repository");
}
