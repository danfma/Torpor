using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// ADR-0019: a <c>OneToMany</c> that owns its key column (<c>.Key(...)</c>): the code generated for
/// the owner, the child's code left alone, and the diagnostics TORP0034, TORP0061 to TORP0063,
/// TORP0006, TORP0026 and TORP0031 that apply to it.
/// </summary>
public sealed class KeyOwningCollectionMappingTests
{
    private const string Domain = """
        using System;
        using System.Collections.Generic;
        using Shop.Kernel;

        namespace Shop;

        public sealed class Invoice
        {
            private Guid _id;
            private readonly IList<Line> _lines = new List<Line>();
            private IList<Invoice> _children = new List<Invoice>();
            private Reference<Line, Guid> _first;
        }

        public sealed class Quote
        {
            private Guid _id;
            private readonly IList<Line> _lines = new List<Line>();
        }

        public sealed class Line
        {
            private Guid _id;
            private decimal _amount;
            private Guid _invoiceKey;
            private Reference<Invoice, Guid> _invoice;
        }
        """;

    private const string InvoiceMapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class InvoiceMapping : ClassMapping<Invoice>
        {
            public InvoiceMapping()
            {
                Table("invoices");
                Id<Guid>("_id");
                OneToMany<Line>("_lines").Key("invoice_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
            }
        }
        """;

    private const string QuoteMapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class QuoteMapping : ClassMapping<Quote>
        {
            public QuoteMapping()
            {
                Table("quotes");
                Id<Guid>("_id");
            }
        }
        """;

    private const string LineMapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class LineMapping : ClassMapping<Line>
        {
            public LineMapping()
            {
                Table("lines");
                Id<Guid>("_id");
                Field<decimal>("_amount");
            }
        }
        """;

    [Test]
    public async Task GeneratesCodeThatCompilesWithoutDiagnostics()
    {
        var (run, output) = Run(InvoiceMapping, QuoteMapping, LineMapping);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task TheEdgeNamesTheKeyColumnAndIsNotInverse()
    {
        var source = Persistence("InvoicePersistence", InvoiceMapping, QuoteMapping, LineMapping);

        await Assert
            .That(source)
            .Contains(
                "new global::Torpor.Sessions.Associations.OneToManyEdge(typeof(global::Shop.Line), \"invoice_id\", (global::Torpor.Mapping.Cascade)7, \"_lines\", global::Torpor.Sessions.Associations.BatchSize.One, global::Torpor.Sessions.Associations.CollectionFieldReader.For<global::Shop.Invoice, global::Shop.Line>(static entity => Accessors.Lines(entity)), OwnsKey: true)"
            );
    }

    [Test]
    public async Task TheCascadeVisitsTheCollectionWithoutABackReference()
    {
        var source = Persistence("InvoicePersistence", InvoiceMapping, QuoteMapping, LineMapping);

        await Assert.That(source).Contains("cascade.Visit(0, ref Accessors.Lines(entity), ");
        await Assert.That(source).DoesNotContain("static child =>");
        await Assert.That(source).DoesNotContain("LinesInverse");
        await Assert.That(source).DoesNotContain("LinesBackReference");
    }

    [Test]
    public async Task TheChildsGeneratedCodeIsUnchangedByAddingKeyToItsOwner()
    {
        var without = InvoiceMapping.Replace(
            """OneToMany<Line>("_lines").Key("invoice_id").Cascade(Cascade.All | Cascade.DeleteOrphans);""",
            ""
        );

        var before = Generated("LineMapping", without, QuoteMapping, LineMapping);
        var after = Generated("LineMapping", InvoiceMapping, QuoteMapping, LineMapping);

        await Assert.That(after).IsEqualTo(before);
    }

    [Test]
    public async Task TheOwnersCodeVerifiesOnlyItsOwnField()
    {
        var source = Persistence("InvoicePersistence", InvoiceMapping, QuoteMapping, LineMapping);

        await Assert.That(source).Contains("field _lines (IList<Shop.Line>)");
        await Assert.That(source).DoesNotContain("back-reference of the collection");
    }

    [Test]
    public async Task EditingTheKeyOfTheOwnerRerunsOnlyTheOwner()
    {
        var original = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(Domain),
            InvoiceMapping,
            QuoteMapping,
            LineMapping
        );

        var edited = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(Domain),
            InvoiceMapping.Replace("invoice_id", "invoice_ref"),
            QuoteMapping,
            LineMapping
        );

        var result = GeneratorHarness
            .Driver()
            .RunGenerators(original)
            .RunGenerators(edited)
            .GetRunResult()
            .Results.Single();

        var reasons = result
            .TrackedSteps[MappingPipeline.ResolveStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .ToList();

        await Assert.That(reasons).Count().IsEqualTo(3);

        await Assert
            .That(reasons.Count(reason => reason == IncrementalStepRunReason.Modified))
            .IsEqualTo(1);

        await Assert
            .That(
                reasons.Count(reason =>
                    reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
                )
            )
            .IsEqualTo(2);
    }

    [Test]
    public async Task NeitherKeyNorInverseIsTorp0034()
    {
        var neither = InvoiceMapping.Replace(
            """.Key("invoice_id").Cascade(Cascade.All | Cascade.DeleteOrphans)""",
            ""
        );

        var (run, _) = Run(neither, QuoteMapping, LineMapping);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0034"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task TheEdgeSaysOptimisticLockFalseOnlyWhenTheMappingDoes()
    {
        var optedOut = InvoiceMapping.Replace(
            """.Cascade(Cascade.All | Cascade.DeleteOrphans)""",
            """.Cascade(Cascade.All | Cascade.DeleteOrphans).OptimisticLock(false)"""
        );

        var opted = Persistence("InvoicePersistence", optedOut, QuoteMapping, LineMapping);
        var plain = Persistence("InvoicePersistence", InvoiceMapping, QuoteMapping, LineMapping);

        await Assert.That(opted).Contains(", OwnsKey: true, OptimisticLock: false)");
        await Assert.That(plain).DoesNotContain("OptimisticLock");
    }

    [Test]
    public async Task AnOptimisticLockThatIsTrueIsTheDefaultAndEmitsNothing()
    {
        var explicitTrue = InvoiceMapping.Replace(
            """.Cascade(Cascade.All | Cascade.DeleteOrphans)""",
            """.Cascade(Cascade.All | Cascade.DeleteOrphans).OptimisticLock(true)"""
        );

        var (run, _) = Run(explicitTrue, QuoteMapping, LineMapping);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(run.Results.All(result => result.Exception is null)).IsTrue();

        await Assert
            .That(Persistence("InvoicePersistence", explicitTrue, QuoteMapping, LineMapping))
            .DoesNotContain("OptimisticLock");
    }

    [Test]
    public async Task AnOptimisticLockThatIsNotAConstantIsTorp0101()
    {
        var variable = InvoiceMapping
            .Replace(
                """.Cascade(Cascade.All | Cascade.DeleteOrphans)""",
                """.Cascade(Cascade.All | Cascade.DeleteOrphans).OptimisticLock(Enabled)"""
            )
            .Replace(
                "public InvoiceMapping()",
                "private static readonly bool Enabled = false;\n    public InvoiceMapping()"
            );

        var (run, _) = Run(variable, QuoteMapping, LineMapping);

        await Assert.That(Ids(run)).Contains("TORP0101");
        await Assert.That(run.Results.All(result => result.Exception is null)).IsTrue();
    }

    [Test]
    public async Task AnOptOutOnACollectionOfAnUnversionedOwnerCompilesWithNoDiagnostic()
    {
        var optedOut = InvoiceMapping.Replace(
            """.Cascade(Cascade.All | Cascade.DeleteOrphans)""",
            """.Cascade(Cascade.All | Cascade.DeleteOrphans).OptimisticLock(false)"""
        );

        var (run, output) = Run(optedOut, QuoteMapping, LineMapping);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(run.Results.All(result => result.Exception is null)).IsTrue();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task KeyAndInverseTogetherIsTorp0061()
    {
        var both = InvoiceMapping.Replace(
            """.Key("invoice_id")""",
            """.Key("invoice_id").Inverse("_invoice")"""
        );

        var (run, _) = Run(both, QuoteMapping, LineMapping);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0061"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task KeyWithoutACascadeIsTorp0062()
    {
        var without = InvoiceMapping.Replace(
            """.Cascade(Cascade.All | Cascade.DeleteOrphans)""",
            ""
        );

        var (run, _) = Run(without, QuoteMapping, LineMapping);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0062"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task KeyWithAnotherCascadeIsTorp0062()
    {
        var other = InvoiceMapping.Replace("Cascade.All | Cascade.DeleteOrphans", "Cascade.All");

        var (run, _) = Run(other, QuoteMapping, LineMapping);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0062"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ACollectionThatIsNotKeyOwningNeedsNoCascade()
    {
        var inverse = InvoiceMapping.Replace(
            """.Key("invoice_id").Cascade(Cascade.All | Cascade.DeleteOrphans)""",
            """.Inverse("_invoice")"""
        );

        var withReference = LineMapping.Replace(
            """Field<decimal>("_amount");""",
            """Field<decimal>("_amount"); ManyToOne<Invoice, Guid>("_invoice");"""
        );

        var (run, _) = Run(inverse, QuoteMapping, withReference);

        await Assert.That(Ids(run)).IsEmpty();
    }

    [Test]
    public async Task ATypeNamedByTwoKeyOwningCollectionsOfDifferentOwnersIsTorp0063()
    {
        var quote = QuoteMapping.Replace(
            """Id<Guid>("_id");""",
            """Id<Guid>("_id"); OneToMany<Line>("_lines").Key("quote_id").Cascade(Cascade.All | Cascade.DeleteOrphans);"""
        );

        var (run, _) = Run(InvoiceMapping, quote, LineMapping);

        await Assert
            .That(Ids(run))
            .IsEquivalentTo(["TORP0063", "TORP0063"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ATypeWithAReferenceToTheOwnerOfItsKeyOwningCollectionIsTorp0063()
    {
        var withReference = LineMapping.Replace(
            """Field<decimal>("_amount");""",
            """Field<decimal>("_amount"); ManyToOne<Invoice, Guid>("_invoice").Column("parent_ref");"""
        );

        var (run, _) = Run(InvoiceMapping, QuoteMapping, withReference);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0063"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AKeyColumnThatIsAColumnOfTheChildIsTorp0006()
    {
        var clash = InvoiceMapping.Replace("invoice_id", "invoice_key");

        var (run, _) = Run(clash, QuoteMapping, ChildWithKeyField());

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0006"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AKeyColumnThatDiffersFromAChildColumnOnlyInCaseIsTorp0026()
    {
        var clash = InvoiceMapping.Replace("invoice_id", "Invoice_Key");

        var (run, _) = Run(clash, QuoteMapping, ChildWithKeyField());

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0026"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AnOwnerThatIsItsOwnChildIsTorp0031()
    {
        var itself = InvoiceMapping.Replace(
            """OneToMany<Line>("_lines").Key("invoice_id")""",
            """OneToMany<Invoice>("_children").Key("parent_id")"""
        );

        var (run, _) = Run(itself, QuoteMapping, LineMapping);

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0031"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ACycleThroughAReferenceAndAKeyOwningCollectionIsTorp0031()
    {
        var cyclic = InvoiceMapping.Replace(
            """Id<Guid>("_id");""",
            """Id<Guid>("_id"); ManyToOne<Line, Guid>("_first");"""
        );

        var (run, _) = Run(cyclic, QuoteMapping, LineMapping);

        await Assert.That(Ids(run)).Contains("TORP0031");
    }

    private static string ChildWithKeyField() =>
        LineMapping.Replace(
            """Field<decimal>("_amount");""",
            """Field<decimal>("_amount"); Field<Guid>("_invoiceKey");"""
        );

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(params string[] sources)
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(domain, sources),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static string Persistence(string type, params string[] sources) =>
        Generated(type.Replace("Persistence", "Mapping"), sources);

    private static string Generated(string file, params string[] sources)
    {
        var (run, _) = Run(sources);

        return run.GeneratedTrees.Single(tree => tree.FilePath.Contains(file + ".g.cs")).ToString();
    }

    private static List<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id)];

    private static List<string> Problems(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];
}
