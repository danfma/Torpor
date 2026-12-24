using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// Many-to-many collections next to table-per-hierarchy mappings (ADR-0035, Slice 3): a root may
/// declare one, and a root or one of its subtypes may be the target.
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
    public async Task AManyToManyOnAHierarchyRootIsEmitted(string field)
    {
        var (run, output) = Compile(Mappings(root: $"ManyToMany<Tag>(\"{field}\"){Table};"));

        await Assert.That(Errors(run, output)).IsEmpty();

        await Assert
            .That(Source(run, "PaymentMapping.g.cs"))
            .Contains("ManyToManyEdge.Owning(typeof(");

        await Assert
            .That(Source(run, "PaymentMapping.g.cs"))
            .Contains("cascade.VisitManyToMany<global::Sample.Tag>(0, ");
    }

    // A query on a subclass names the collection it inherits from the root.
    [Test]
    public async Task ASubclassNamesTheManyToManyItInherits()
    {
        var (run, output) = Compile(Mappings(root: $"ManyToMany<Tag>(\"_tags\"){Table};"));

        await Assert.That(Errors(run, output)).IsEmpty();

        var named = run.Results[0]
            .GeneratedSources.Select(source => source.SourceText.ToString())
            .Single(text =>
                text.Contains("class CardPaymentAssociations", StringComparison.Ordinal)
            );

        await Assert.That(named).Contains("Tags");
    }

    // A subtype with a collection of its own splits the bodies by type; every type keeps the root's.
    [Test]
    public async Task ARootsManyToManySurvivesASubtypeThatDeclaresACollection()
    {
        var (run, output) = Compile(
            Mappings(
                root: $"ManyToMany<Tag>(\"_tags\"){Table};",
                card: "Bag<string>(\"_notes\").Table(\"notes\").Key(\"owner_id\").Element(e => e.Column(\"value\"));"
            )
        );

        await Assert.That(Errors(run, output)).IsEmpty();

        var visits = Source(run, "PaymentMapping.g.cs")
            .Split("cascade.VisitManyToMany<global::Sample.Tag>(0, ");

        await Assert.That(visits.Length).IsEqualTo(3);
    }

    [Test]
    [Arguments("Payment", "_payments")]
    [Arguments("CardPayment", "_cards")]
    public async Task AManyToManyToATypeOfAHierarchyIsEmitted(string target, string field)
    {
        var (run, output) = Compile(
            Mappings(invoice: $"ManyToMany<{target}>(\"{field}\"){Table};")
        );

        await Assert.That(Errors(run, output)).IsEmpty();
        await Assert.That(Emitted(run, "InvoiceMapping.g.cs")).IsTrue();
    }

    [Test]
    public async Task BothSidesAcrossAHierarchyAreEmitted()
    {
        var (run, output) = Compile(
            Mappings(
                root: $"ManyToMany<Tag>(\"_tags\"){Table};",
                tag: "ManyToMany<Payment>(\"_payments\").Inverse(\"_tags\");"
            )
        );

        await Assert.That(Errors(run, output)).IsEmpty();
        await Assert.That(Emitted(run, "TagMapping.g.cs")).IsTrue();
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

    private static IEnumerable<string> Errors(GeneratorDriverRunResult run, Compilation output) =>
        run
            .Diagnostics.Concat(output.GetDiagnostics())
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .Select(diagnostic => diagnostic.ToString());

    private static string Source(GeneratorDriverRunResult run, string suffix) =>
        run.Results[0]
            .GeneratedSources.Single(source =>
                source.HintName.EndsWith(suffix, StringComparison.Ordinal)
            )
            .SourceText.ToString();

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
