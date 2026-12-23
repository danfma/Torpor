using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Contexts;

/// <summary><c>[Query]</c> in the repository of a hierarchy type.</summary>
public sealed class HierarchyTextQueryTests
{
    private const string NoCollection = "";

    [Test]
    public async Task AQueryOfASubtypeReadsItsOwnAndItsInheritedColumns()
    {
        var run = Run(
            "CardPayment",
            "[Torpor.Contexts.Query(\"from p in CardPayments where p.LastFour == lastFour && p.Amount == amount select p\")]",
            "ValueTask<IList<CardPayment>> By(string lastFour, long amount)"
        );

        await Assert.That(HierarchyContextHarness.Ids(run)).IsEqualTo("");
        await Assert.That(ContextHarness.ErrorsOf(run.Output)).IsEqualTo("");

        var source = ContextHarness.ContextSourceOf(run.Run, "Ledger");

        await Assert.That(source).Contains("Query<global::Shop.CardPayment>()");
        await Assert.That(source).Contains("CardPaymentColumns.Amount.Eq(@amount)");
    }

    [Test]
    public async Task AQueryThatReturnsATypeNoRowCanBeOfIsRefusedForThat()
    {
        var run = Run(
            "Payment",
            "[Torpor.Contexts.Query(\"from p in Payments select p\")]",
            "ValueTask<IList<VoucherPayment>> Vouchers()",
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

    private const string FetchOrSql =
        "fetch it through an Association parameter, or test its rows in [Sql]";

    private const string Labels =
        "Bag<string>(\"_labels\").Table(\"card_labels\").Key(\"payment_id\").Element(e => e.Column(\"label\"));";

    private const string Marks =
        "Bag<string>(\"_marks\").Table(\"payment_marks\").Key(\"payment_id\").Element(e => e.Column(\"mark\"));";

    private const string Refunds =
        "OneToMany<Refund>(\"_refunds\").Key(\"card_id\").Cascade(Cascade.All | Cascade.DeleteOrphans);";

    [Test]
    [Arguments("CardPayment", "Refunds")]
    [Arguments("CardPayment", "Labels")]
    [Arguments("CreditCardPayment", "Refunds")]
    [Arguments("CreditCardPayment", "Labels")]
    [Arguments("CreditCardPayment", "Marks")]
    public async Task ACollectionOfASubtypeOrOfItsAncestorIsNamedAsACollection(
        string type,
        string collection
    )
    {
        var run = HierarchyContextHarness.Run(
            NoCollection,
            Context(
                type,
                $"[Torpor.Contexts.Query(\"from p in {type}s where p.{collection} == null select p\")]",
                $"ValueTask<IList<{type}>> By()"
            ),
            card: Refunds + Labels,
            root: Marks
        );

        await Assert
            .That(MessagesOf(run))
            .Contains(
                $"'p.{collection}', which reads a collection, is not supported yet; {FetchOrSql}"
            );
    }

    [Test]
    [Arguments(
        "Bag<string>(\"_notes\").Table(\"wallet_notes\").Key(\"wallet_id\").Element(e => e.Column(\"note\"));",
        "Notes",
        FetchOrSql
    )]
    [Arguments(
        "ManyToMany<Refund>(\"_returns\").Table(\"wallet_returns\").Key(\"wallet_id\").ManyToMany(\"refund_id\");",
        "Returns",
        "test its rows in [Sql]"
    )]
    public async Task ACollectionThatIsNoOneToManyIsNamedAsACollection(
        string mapping,
        string collection,
        string advice
    )
    {
        var run = HierarchyContextHarness.Run(
            mapping,
            Context(
                "Wallet",
                $"[Torpor.Contexts.Query(\"from w in Wallets where w.{collection} == null select w\")]",
                "ValueTask<IList<Wallet>> By()"
            )
        );

        await Assert
            .That(MessagesOf(run))
            .Contains(
                $"'w.{collection}', which reads a collection, is not supported yet; {advice}"
            );
    }

    private static string MessagesOf(ContextRun run) =>
        string.Join('\n', run.Run.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private static ContextRun Run(
        string aggregate,
        string attribute,
        string method,
        string moreMappings = ""
    ) =>
        HierarchyContextHarness.Run(
            NoCollection,
            Context(aggregate, attribute, method),
            moreMappings
        );

    private static string Context(string aggregate, string attribute, string method) => $$"""
        using System.Collections.Generic;
        using System.Threading.Tasks;
        using Torpor.Contexts;

        namespace Shop.Persistence;

        [Aggregate(typeof({{aggregate}}))]
        public sealed partial class Ledger
        {
            public sealed partial class {{aggregate}}Repository
            {
                {{attribute}}
                public partial {{method}};
            }
        }
        """;
}
