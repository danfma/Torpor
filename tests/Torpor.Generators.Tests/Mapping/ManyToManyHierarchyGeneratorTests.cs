using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// Many-to-many collections next to table-per-hierarchy mappings (ADR-0035, limits of Slice 1):
/// every shape where the declaring side or the target is in a hierarchy is refused, never dropped.
/// </summary>
public sealed class ManyToManyHierarchyGeneratorTests
{
    private const string Domain = """
        #pragma warning disable CS0169, CS0414, CS0649

        using System.Collections.Generic;

        namespace Sample;

        public abstract class Labelled
        {
            private IList<Tag> _inherited;
        }

        public class Payment : Labelled
        {
            private long _id;
            private IList<Tag> _tags;
            private IList<string> _references;
        }

        public sealed class CardPayment : Payment
        {
            private IList<Tag> _cardTags;
            private IList<string> _notes;
        }

        public sealed class Invoice
        {
            private long _id;
            private IList<Payment> _payments;
            private IList<CardPayment> _cards;
            private IList<Tag> _labels;
        }

        public sealed class Tag
        {
            private long _id;
            private IList<Payment> _payments;
        }
        """;

    private const string Table = ".Table(\"links\").Key(\"owner_id\").ManyToMany(\"target_id\")";

    [Test]
    [Arguments("_tags")]
    [Arguments("_inherited")]
    public async Task AManyToManyOnAHierarchyRootIsRefused(string field)
    {
        var run = Run(Mappings(root: $"ManyToMany<Tag>(\"{field}\"){Table};"));

        await Refused(run, $"The many-to-many collection '{field}' of 'Sample.Payment'");
        await Assert.That(Emitted(run, "PaymentMapping.g.cs")).IsFalse();
        await Assert.That(Emitted(run, "TagMapping.g.cs")).IsTrue();
    }

    [Test]
    [Arguments("Payment", "_payments")]
    [Arguments("CardPayment", "_cards")]
    public async Task AManyToManyToATypeOfAHierarchyIsRefused(string target, string field)
    {
        var run = Run(Mappings(invoice: $"ManyToMany<{target}>(\"{field}\"){Table};"));

        await Refused(
            run,
            $"A many-to-many collection of 'Sample.{target}', a type of a hierarchy,"
        );

        await Assert.That(Emitted(run, "InvoiceMapping.g.cs")).IsFalse();
        await Assert.That(Emitted(run, "PaymentMapping.g.cs")).IsTrue();
    }

    [Test]
    public async Task AnInverseSideOfAHierarchyTypeIsRefusedForTheHierarchyNotForItsInverse()
    {
        var run = Run(Mappings(invoice: "ManyToMany<CardPayment>(\"_cards\").Inverse(\"_x\");"));

        await Refused(run, "'Sample.CardPayment', a type of a hierarchy,");

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id))
            .DoesNotContain("TORP0177");
    }

    [Test]
    public async Task BothSidesAcrossAHierarchyAreRefused()
    {
        var run = Run(
            Mappings(
                root: $"ManyToMany<Tag>(\"_tags\"){Table};",
                tag: "ManyToMany<Payment>(\"_payments\").Inverse(\"_tags\");"
            )
        );

        await Refused(run, "The many-to-many collection '_tags' of 'Sample.Payment'");
        await Refused(run, "A many-to-many collection of 'Sample.Payment', a type of a hierarchy,");
        await Assert.That(Emitted(run, "TagMapping.g.cs")).IsFalse();
    }

    [Test]
    public async Task AReferenceIntoTheRefusedHierarchyAddsNoDiagnosticOfItsOwn()
    {
        var run = Run(
            Mappings(
                root: $"ManyToMany<Tag>(\"_tags\"){Table};",
                invoice: "OneToMany<Payment>(\"_payments\").Key(\"invoice_id\").Cascade(Cascade.All | Cascade.DeleteOrphans);"
            )
        );

        await Refused(run, "The many-to-many collection '_tags' of 'Sample.Payment'");

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id).Distinct())
            .IsEquivalentTo(["TORP0166"], CollectionOrdering.Any);
    }

    [Test]
    [Arguments(
        "Bag<string>(\"_references\").Table(\"links\").Key(\"owner_id\").Element(e => e.Column(\"value\"));",
        ""
    )]
    [Arguments(
        "",
        "Bag<string>(\"_notes\").Table(\"links\").Key(\"owner_id\").Element(e => e.Column(\"value\"));"
    )]
    public async Task AJoinTableThatABagOfAHierarchyTakesReportsTORP0176(string root, string card)
    {
        var run = Run(
            Mappings(root: root, card: card, invoice: $"ManyToMany<Tag>(\"_labels\"){Table};")
        );

        await Assert
            .That(run.Diagnostics.Select(diagnostic => diagnostic.Id).Distinct())
            .IsEquivalentTo(["TORP0176"], CollectionOrdering.Any);
    }

    [Test]
    public async Task AManyToManyOnASubclassMappingDoesNotCompile()
    {
        var (_, output) = Compile(Mappings(card: $"ManyToMany<Tag>(\"_cardTags\"){Table};"));

        await Assert
            .That(output.GetDiagnostics().Select(diagnostic => diagnostic.Id))
            .Contains("CS0103");
    }

    private static string Mappings(
        string root = "",
        string card = "",
        string invoice = "",
        string tag = ""
    ) => $$"""
        using Torpor.Mapping;

        namespace Sample;

        internal sealed class PaymentMapping : ClassMapping<Payment>
        {
            public PaymentMapping()
            {
                Table("payments");
                Id<long>("_id").Column("id");
                Discriminator<string>("kind");
                DiscriminatorValue("payment");
                {{root}}
            }
        }

        internal sealed class CardPaymentMapping : SubclassMapping<CardPayment>
        {
            public CardPaymentMapping()
            {
                DiscriminatorValue("card");
                {{card}}
            }
        }

        internal sealed class InvoiceMapping : ClassMapping<Invoice>
        {
            public InvoiceMapping()
            {
                Table("invoices");
                Id<long>("_id").Column("id");
                {{invoice}}
            }
        }

        internal sealed class TagMapping : ClassMapping<Tag>
        {
            public TagMapping()
            {
                Table("tags");
                Id<long>("_id").Column("id");
                {{tag}}
            }
        }
        """;

    private static async Task Refused(GeneratorDriverRunResult run, string feature)
    {
        await Assert.That(run.Results.Single().Exception).IsNull();

        await Assert
            .That(
                run.Diagnostics.Any(diagnostic =>
                    diagnostic.Id == "TORP0166"
                    && diagnostic
                        .GetMessage(CultureInfo.InvariantCulture)
                        .Contains(feature, StringComparison.Ordinal)
                )
            )
            .IsTrue();
    }

    private static bool Emitted(GeneratorDriverRunResult run, string suffix) =>
        run.Results[0]
            .GeneratedSources.Any(source =>
                source.HintName.EndsWith(suffix, StringComparison.Ordinal)
            );

    private static GeneratorDriverRunResult Run(string mapping) => Compile(mapping).Run;

    private static (GeneratorDriverRunResult Run, Compilation Output) Compile(string mapping)
    {
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationWithDomainSources([Domain, mapping]),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }
}
