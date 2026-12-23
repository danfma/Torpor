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
