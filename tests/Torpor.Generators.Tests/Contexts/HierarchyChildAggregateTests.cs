using System.Linq;
using System.Threading.Tasks;
using Torpor.Generators.Tests.Mapping;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// The repository of the flat child of a hierarchy's collection follows what the collection owns
/// (ADR-0023, Decision 2).
/// </summary>
public sealed class HierarchyChildAggregateTests
{
    private const string Domain = """
        #pragma warning disable CS0169, CS0414, CS0649

        using System;
        using System.Collections.Generic;

        namespace Shop;

        public class Payment
        {
            private Guid _id;
            private IList<Line> _history = [];
        }

        public sealed class CardPayment : Payment
        {
            private IList<Line> _lines = [];
        }

        public sealed class Line
        {
            private Guid _id;
        }
        """;

    private const string Mappings = """
        using System;
        using Shop;
        using Torpor.Mapping;
        using Torpor.Sessions;

        namespace Shop.Persistence;

        public sealed class PaymentMapping : ClassMapping<Payment>
        {
            public PaymentMapping()
            {
                Table("payments");
                Id<Guid>("_id");
                Discriminator<string>("kind");
                DiscriminatorValue("payment");
                /*root*/
            }
        }

        public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
        {
            public CardPaymentMapping()
            {
                DiscriminatorValue("card");
                /*card*/
            }
        }

        public sealed class LineMapping : ClassMapping<Line>
        {
            public LineMapping()
            {
                Table("lines");
                Id<Guid>("_id");
            }
        }
        """;

    private const string Context = """
        using Shop;
        using Torpor.Contexts;

        namespace Shop.Persistence;

        [Aggregate(typeof(Line))]
        public sealed partial class Ledger;
        """;

    [Test]
    [Arguments("/*root*/", "_history", "Payment.History")]
    [Arguments("/*card*/", "_lines", "CardPayment.Lines")]
    public async Task AChildOfAKeyOwningCollectionOfAHierarchyGetsARepositoryWithoutAdd(
        string placeholder,
        string field,
        string collection
    )
    {
        var mappings = Mappings.Replace(
            placeholder,
            $"OneToMany<Line>(\"{field}\").Key(\"owner_id\").Cascade(Cascade.All | Cascade.DeleteOrphans);"
        );

        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(Domain),
            mappings,
            Context
        );

        var run = GeneratorHarness.Driver().RunGenerators(compilation).GetRunResult();
        var generated = ContextHarness.ContextSourceOf(run, "Ledger");

        await Assert
            .That(run.Diagnostics.Select(found => found.Id))
            .IsEquivalentTo(["TORP0075"], CollectionOrdering.Any);

        await Assert.That(run.Diagnostics.Single().ToString()).Contains(collection);
        await Assert.That(generated).Contains("class LineRepository");
        await Assert.That(generated).DoesNotContain("public void Add(");
    }

    [Test]
    public async Task ACollectionOfAClassNoRowCanBeOfTakesNoAddFromItsChild()
    {
        const string domain = """

            public abstract class VoucherPayment : Payment
            {
                private IList<Line> _vouchers = [];
            }
            """;

        const string mapping = """

            public sealed class VoucherPaymentMapping : SubclassMapping<VoucherPayment>
            {
                public VoucherPaymentMapping()
                {
                    OneToMany<Line>("_vouchers").Key("owner_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                }
            }
            """;

        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(Domain + domain),
            Mappings + mapping,
            Context
        );

        var run = GeneratorHarness.Driver().RunGenerators(compilation).GetRunResult();

        await Assert
            .That(run.Diagnostics.Select(found => found.Id))
            .IsEquivalentTo(["TORP0168"], CollectionOrdering.Any);

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "Ledger"))
            .Contains("public void Add(");
    }
}
