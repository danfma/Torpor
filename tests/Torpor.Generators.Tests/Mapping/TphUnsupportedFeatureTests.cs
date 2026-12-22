using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// TORP0166: what a table-per-hierarchy mapping cannot do yet is an error at the mapping that asks
/// for it, never code left out in silence.
/// </summary>
public sealed class TphUnsupportedFeatureTests
{
    private const string Domain = """
        #pragma warning disable CS0169, CS0414, CS0649

        using System;
        using System.Collections.Generic;

        namespace Shop;

        public sealed class Customer
        {
            private Guid _id;
        }

        public class Payment
        {
            private Guid _id;
            private Customer _payer = null!;
            private IList<Line> _history = [];
        }

        public sealed class CardPayment : Payment
        {
            private Customer _issuer = null!;
            private IList<Line> _lines = [];
        }

        public sealed class Line
        {
            private Guid _id;
            private Payment _payment = null!;
        }

        public sealed class Invoice
        {
            private Guid _id;
            private Payment _payment = null!;
            private CardPayment _card = null!;
            private IList<Payment> _payments = [];
        }

        public abstract class Voucher
        {
            private Guid _id;
        }

        public abstract class Coupon : Voucher
        {
            private string _campaign = "";
        }

        public sealed class Gift : Voucher { }
        """;

    private const string Hierarchy = """
        using System;
        using Shop;
        using Torpor.Mapping;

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
        """;

    [Test]
    [Arguments("/*root*/", "ManyToOne<Customer, Guid>(\"_payer\");", "reference '_payer'")]
    [Arguments(
        "/*root*/",
        "OneToMany<Line>(\"_history\").Key(\"payment_id\").Cascade(Cascade.All | Cascade.DeleteOrphans);",
        "collection '_history'"
    )]
    [Arguments("/*card*/", "ManyToOne<Customer, Guid>(\"_issuer\");", "reference '_issuer'")]
    [Arguments(
        "/*card*/",
        "OneToMany<Line>(\"_lines\").Key(\"card_id\").Cascade(Cascade.All | Cascade.DeleteOrphans);",
        "collection '_lines'"
    )]
    public async Task AnAssociationInAHierarchyIsRefused(
        string placeholder,
        string declaration,
        string feature
    )
    {
        var lines = """

            public sealed class LineMapping : ClassMapping<Line>
            {
                public LineMapping()
                {
                    Table("lines");
                    Id<Guid>("_id");
                }
            }

            public sealed class CustomerMapping : ClassMapping<Customer>
            {
                public CustomerMapping()
                {
                    Table("customers");
                    Id<Guid>("_id");
                }
            }
            """;

        var run = Run(Hierarchy.Replace(placeholder, declaration) + lines);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Messages(run)).Contains("TORP0166");
        await Assert.That(Messages(run)).Contains(feature);
        await Assert.That(Generated(run, "PaymentMapping.g.cs")).IsFalse();
        await Assert.That(Generated(run, "LineMapping.g.cs")).IsTrue();
    }

    [Test]
    [Arguments("ManyToOne<Payment, Guid>(\"_payment\");", "reference to 'Shop.Payment'")]
    [Arguments("ManyToOne<CardPayment, Guid>(\"_card\");", "reference to 'Shop.CardPayment'")]
    [Arguments(
        "OneToMany<Payment>(\"_payments\").Key(\"invoice_id\").Cascade(Cascade.All | Cascade.DeleteOrphans);",
        "collection of 'Shop.Payment'"
    )]
    public async Task AnAssociationWithAHierarchyTypeIsRefused(string declaration, string feature)
    {
        var invoice = $$"""

            public sealed class InvoiceMapping : ClassMapping<Invoice>
            {
                public InvoiceMapping()
                {
                    Table("invoices");
                    Id<Guid>("_id");
                    {{declaration}}
                }
            }
            """;

        var run = Run(Hierarchy + invoice);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Messages(run)).Contains("TORP0166");
        await Assert.That(Messages(run)).Contains(feature);
        await Assert.That(Generated(run, "InvoiceMapping.g.cs")).IsFalse();
        await Assert.That(Generated(run, "PaymentMapping.g.cs")).IsTrue();
    }

    [Test]
    public async Task AnElementCollectionOnAHierarchyRootIsRefused()
    {
        var mappings = """
            using System;
            using System.Collections.Generic;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class TagsMapping : ClassMapping<Shop.Tagged>
            {
                public TagsMapping()
                {
                    Table("tagged");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                    DiscriminatorValue("tagged");
                    Bag<string>("_tags").Table("tags").Key("tagged_id").Element(element => element.Column("tag"));
                }
            }
            """;

        var domain =
            Domain
            + """

                public class Tagged
                {
                    private Guid _id;
                    private IList<string> _tags = [];
                }
                """;

        var run = Run(mappings, domain);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Messages(run)).Contains("TORP0166");
        await Assert.That(Messages(run)).Contains("element collection");
        await Assert.That(run.GeneratedTrees).IsEmpty();
    }

    [Test]
    public async Task ColumnsNoConcreteTypeStoresAreRefused()
    {
        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class VoucherMapping : ClassMapping<Voucher>
            {
                public VoucherMapping()
                {
                    Table("vouchers");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }

            public sealed class CouponMapping : SubclassMapping<Coupon>
            {
                public CouponMapping()
                {
                    Field<string>("_campaign");
                }
            }

            public sealed class GiftMapping : SubclassMapping<Gift>
            {
                public GiftMapping()
                {
                    DiscriminatorValue("gift");
                }
            }
            """;

        var run = Run(mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id))
            .IsEquivalentTo(["TORP0167"], CollectionOrdering.Any);

        await Assert.That(Messages(run)).Contains("Shop.Coupon");
        await Assert.That(run.GeneratedTrees).IsEmpty();
    }

    /// <summary>An aggregate is refused, and its queries throw, so no other error follows.</summary>
    [Test]
    public async Task AContextAggregateOfAHierarchyTypeIsRefused()
    {
        var (run, output) = RunContext(
            """
            [Aggregate(typeof(Payment))]
            public sealed partial class Ledger
            {
                public sealed partial class PaymentRepository
                {
                    [Sql("SELECT 1")]
                    public partial ValueTask<long> Count();
                }
            }
            """
        );

        await Assert.That(run.Results.Single().Exception).IsNull();

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id))
            .IsEquivalentTo(["TORP0166"], CollectionOrdering.Any);

        await Assert.That(Messages(run)).Contains("The aggregate of 'Payment'");
        await Assert.That(ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("[Sql(\"SELECT count(*) FROM {Payment}\")] public partial ValueTask<long> Count();")]
    [Arguments("[Sql(\"SELECT 1\")] public partial ValueTask<IList<CardPayment>> Cards();")]
    [Arguments("[Sql(\"SELECT 1\")] public partial ValueTask<long> CountOf(Payment payment);")]
    public async Task AQueryThatUsesAHierarchyTypeIsRefused(string method)
    {
        var (run, output) = RunContext(
            $$"""
            [Aggregate(typeof(Line))]
            public sealed partial class Ledger
            {
                public sealed partial class LineRepository
                {
                    {{method}}
                }
            }
            """
        );

        await Assert.That(run.Results.Single().Exception).IsNull();

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id))
            .IsEquivalentTo(["TORP0166"], CollectionOrdering.Any);

        await Assert.That(Messages(run)).Contains("The query '");
        await Assert.That(ErrorsOf(output)).IsEqualTo("");
    }

    /// <summary>The flat <c>Line</c> and a hierarchy, with a context declared in a file of its own.</summary>
    private static (GeneratorDriverRunResult Run, Compilation Output) RunContext(string context)
    {
        const string line = """

            public sealed class LineMapping : ClassMapping<Line>
            {
                public LineMapping()
                {
                    Table("lines");
                    Id<Guid>("_id");
                }
            }
            """;

        var declarations = $"""
            using System.Collections.Generic;
            using System.Threading.Tasks;
            using Shop;
            using Torpor.Contexts;

            namespace Shop.Persistence;

            {context}
            """;

        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(Domain),
            Hierarchy + line,
            declarations
        );

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return (driver.GetRunResult(), output);
    }

    private static string ErrorsOf(Compilation output) =>
        string.Join(
            "\n",
            output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
        );

    private static bool Generated(GeneratorDriverRunResult run, string file) =>
        run.GeneratedTrees.Any(tree =>
            tree.FilePath.EndsWith("Shop.Persistence." + file, StringComparison.Ordinal)
        );

    private static string Messages(GeneratorDriverRunResult run) =>
        string.Join("\n", run.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private static GeneratorDriverRunResult Run(string mappings, string domain = Domain)
    {
        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(domain),
            mappings
        );

        return GeneratorHarness.Driver().RunGenerators(compilation).GetRunResult();
    }
}
