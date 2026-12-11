using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Torpor.Generators.Mapping;

namespace Torpor.Generators.Tests.Mapping;

public sealed class IncrementalCachingTests
{
    [Test]
    public async Task UnrelatedEditDoesNotModifyMappingWithComponentsReferencesAndGeneratedVersion()
    {
        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(CriteriaColumnSources.Domain),
            CriteriaColumnSources.Mappings
        );

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                "namespace Other; public sealed class Unrelated : System.Exception { }",
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options
            )
        );

        var outputs = RunAfterEdit(compilation, edited)
            .TrackedSteps[MappingPipeline.ResolveStep]
            .SelectMany(step => step.Outputs)
            .Where(output => output.Value is MappingResult { Map.EntityName: "Order" })
            .ToList();

        var reused = outputs.All(output =>
            output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
        );

        await Assert.That(outputs.Count).IsEqualTo(1);
        await Assert.That(reused).IsTrue();
    }

    [Test]
    public async Task UnrelatedFileDoesNotModifyMapping()
    {
        // A new file changes the compilation, so the semantic transform may re-run (Unchanged)
        // or be skipped (Cached); either way the mapping must not be Modified or New.
        var compilation = GeneratorHarness.Compilation(ShopSources.Mapping(ShopSources.ValidBody));

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                "namespace Other; public sealed class Unrelated : System.Exception { }",
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options
            )
        );

        var reasons = MappingReasonsAfterEdit(compilation, edited);

        var reused = reasons.All(reason =>
            reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
        );

        await Assert.That(reasons.Count).IsEqualTo(1);
        await Assert.That(reused).IsTrue();
    }

    [Test]
    public async Task UnrelatedFileLeavesDiagnosticFreeMappingOutOfTheReportingStep()
    {
        var compilation = GeneratorHarness.Compilation(ShopSources.Mapping(ShopSources.ValidBody));

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                "namespace Other; public sealed class Unrelated : System.Exception { }",
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options
            )
        );

        var result = RunAfterEdit(compilation, edited);

        var reporting = ReportingStepsOf(result).SelectMany(step => step.Outputs);

        var reasons = ReadReasons(result);

        await Assert.That(reporting).IsEmpty();

        await Assert
            .That(
                reasons.All(reason =>
                    reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
                )
            )
            .IsTrue();
    }

    [Test]
    public async Task MappingWithDiagnosticsReachesTheReportingStep()
    {
        var compilation = GeneratorHarness.Compilation(
            "#nullable disable\n"
                + ShopSources.Mapping(
                    """
                    Table("orders");
                    Id<Guid>("_id");
                    Field<string>("_notes");
                    """
                )
        );

        var result = GeneratorHarness
            .Driver()
            .RunGenerators(compilation)
            .GetRunResult()
            .Results.Single();

        await Assert.That(ReportingStepsOf(result).SelectMany(step => step.Outputs)).IsNotEmpty();
    }

    [Test]
    public async Task TriviaEditInMappingFileKeepsModelUnchanged()
    {
        // Editing the mapping's own file makes Roslyn re-run the transform for it; the model must
        // compare equal, which fails if it holds syntax nodes, symbols or locations. (An edit in
        // another file does not catch that: the mapping's tree instance is reused.)
        var compilation = GeneratorHarness.Compilation(ShopSources.Mapping(ShopSources.ValidBody));
        var original = GeneratorHarness.SourceTrees(compilation).Single();
        var trailingComment = new TextChange(new TextSpan(original.Length, 0), "\n// edited\n");

        var edited = compilation.ReplaceSyntaxTree(
            original,
            original.WithChangedText(original.GetText().WithChanges(trailingComment))
        );

        var reasons = MappingReasonsAfterEdit(compilation, edited);

        await Assert
            .That(string.Join(",", reasons))
            .IsEqualTo(nameof(IncrementalStepRunReason.Unchanged));
    }

    [Test]
    public async Task SemanticChangeInAnotherFileModifiesMapping()
    {
        // The mapping's file is untouched; the property type it reads changes in the domain file.
        const string domain = """
            namespace Shop;

            public sealed class Ticket
            {
                private System.Guid _id;

                public string Code { get; init; } = "";
            }
            """;

        const string mapping = """
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class TicketMapping : ClassMapping<Ticket>
            {
                public TicketMapping()
                {
                    Table("tickets");
                    Id<System.Guid>("_id");
                    Property(ticket => ticket.Code);
                }
            }
            """;

        var compilation = GeneratorHarness.CompilationWithDomainSources(mapping, domain);
        var original = compilation.SyntaxTrees.Last();

        var edited = compilation.ReplaceSyntaxTree(
            original,
            original.WithChangedText(
                SourceText.From(
                    domain.Replace("string Code { get; init; } = \"\";", "int Code { get; init; }")
                )
            )
        );

        var reasons = MappingReasonsAfterEdit(compilation, edited);

        await Assert
            .That(string.Join(",", reasons))
            .IsEqualTo(nameof(IncrementalStepRunReason.Modified));
    }

    [Test]
    public async Task FieldEditInMappingKeepsRegistryCached()
    {
        var compilation = GeneratorHarness.Compilation(ShopSources.Mapping(ShopSources.ValidBody));
        var original = GeneratorHarness.SourceTrees(compilation).Single();

        var editedBody = ShopSources.ValidBody.Replace(
            "Field<string?>(\"_notes\");",
            "Field<string?>(\"_notes\").Column(\"remarks\");"
        );

        var edited = compilation.ReplaceSyntaxTree(
            original,
            original.WithChangedText(SourceText.From(ShopSources.Mapping(editedBody)))
        );

        var result = RunAfterEdit(compilation, edited);

        var registryReasons = result
            .TrackedSteps[MappingPipeline.RegistryStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .ToList();

        var registryReused = registryReasons.All(reason =>
            reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
        );

        await Assert
            .That(string.Join(",", ReadReasons(result)))
            .IsEqualTo(nameof(IncrementalStepRunReason.Modified));

        await Assert.That(registryReasons.Count).IsEqualTo(1);
        await Assert.That(registryReused).IsTrue();

        // Without duplicate entities the TORP0023 step has nothing to pair with the compilation.
        await Assert
            .That(
                result.TrackedSteps.TryGetValue(MappingPipeline.DuplicateStep, out var duplicates)
                    ? duplicates.SelectMany(step => step.Outputs).Count()
                    : 0
            )
            .IsEqualTo(0);
    }

    [Test]
    public async Task IdentifierTypeEditInMappingRegeneratesRegistry()
    {
        // The registry closes MappingCatalog.Add over TId, so the identifier type is part of it.
        const string domain = """
            namespace Shop;

            public sealed class Ticket
            {
                private System.Guid _id;
                private long _number;
            }
            """;

        const string mapping = """
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class TicketMapping : ClassMapping<Ticket>
            {
                public TicketMapping()
                {
                    Table("tickets");
                    Id<System.Guid>("_id");
                }
            }
            """;

        var compilation = GeneratorHarness.CompilationWithDomainSources(mapping, domain);
        var original = compilation.SyntaxTrees.First();

        var edited = compilation.ReplaceSyntaxTree(
            original,
            original.WithChangedText(
                SourceText.From(
                    mapping.Replace("Id<System.Guid>(\"_id\")", "Id<long>(\"_number\")")
                )
            )
        );

        var registryReasons = RunAfterEdit(compilation, edited)
            .TrackedSteps[MappingPipeline.RegistryStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason);

        await Assert
            .That(string.Join(",", registryReasons))
            .IsEqualTo(nameof(IncrementalStepRunReason.Modified));
    }

    [Test]
    public async Task ConverterEditInMappingRegeneratesRegistry()
    {
        // AddTo registers each converter's domain type (ADR-0006, Decision 5), so a converter is
        // part of the registry.
        const string domain = """
            namespace Shop;

            public enum Grade { Low, High }

            public sealed class Ticket
            {
                private System.Guid _id;
                private Grade _grade;
            }
            """;

        const string mapping = """
            using Shop;
            using Torpor.Conversion;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class GradeConverter : IValueConverter<Grade, string>
            {
                public static string ToProvider(Grade value) => value.ToString();

                public static Grade FromProvider(string value) => System.Enum.Parse<Grade>(value);
            }

            public sealed class GradeNumberConverter : IValueConverter<Grade, int>
            {
                public static int ToProvider(Grade value) => (int)value;

                public static Grade FromProvider(int value) => (Grade)value;
            }

            public sealed class TicketMapping : ClassMapping<Ticket>
            {
                public TicketMapping()
                {
                    Table("tickets");
                    Id<System.Guid>("_id");
                    Field<Grade>("_grade").ConvertedBy<GradeConverter, string>();
                }
            }
            """;

        var compilation = GeneratorHarness.CompilationWithDomainSources(mapping, domain);
        var original = compilation.SyntaxTrees.First();

        var edited = compilation.ReplaceSyntaxTree(
            original,
            original.WithChangedText(
                SourceText.From(
                    mapping.Replace(
                        "ConvertedBy<GradeConverter, string>()",
                        "ConvertedBy<GradeNumberConverter, int>()"
                    )
                )
            )
        );

        var registryReasons = RunAfterEdit(compilation, edited)
            .TrackedSteps[MappingPipeline.RegistryStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason);

        await Assert
            .That(string.Join(",", registryReasons))
            .IsEqualTo(nameof(IncrementalStepRunReason.Modified));
    }

    [Test]
    public async Task UnrelatedFileKeepsTheEnumStoragesCached()
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources(EnumDomain, EnumMapping);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                "namespace Other; public sealed class Unrelated : System.Exception { }",
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options
            )
        );

        var outputs = RunAfterEdit(compilation, edited)
            .TrackedSteps[MappingPipeline.EnumStorageStep]
            .SelectMany(step => step.Outputs)
            .ToList();

        var reused = outputs.All(output =>
            output.Reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
        );

        await Assert.That(outputs.Count).IsEqualTo(2);
        await Assert.That(reused).IsTrue();
    }

    [Test]
    public async Task ChangingANameModifiesOnlyTheStorageItBelongsTo()
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources(EnumDomain, EnumMapping);

        var edited = GeneratorHarness.CompilationWithDomainSources(
            EnumDomain,
            EnumMapping.Replace(
                "EnumNaming.SnakeCase",
                "EnumNaming.UpperSnakeCase",
                System.StringComparison.Ordinal
            )
        );

        var reasons = RunAfterEdit(compilation, edited)
            .TrackedSteps[MappingPipeline.EnumStorageStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .OrderBy(reason => reason)
            .ToList();

        var reused = reasons.Count(reason =>
            reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
        );

        await Assert.That(reasons.Count).IsEqualTo(2);
        await Assert.That(reused).IsEqualTo(1);
    }

    private const string EnumDomain = """
        #pragma warning disable CS0169
        namespace Shop;

        public enum Grade { Low, High }

        public enum Level { Small, Large }

        public sealed class Pupil
        {
            private System.Guid _id;
            private Grade _grade;
            private Level _level;
        }
        """;

    private const string EnumMapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class PupilMapping : ClassMapping<Pupil>
        {
            public PupilMapping()
            {
                Table("pupils");
                Id<Guid>("_id");
                Field<Grade>("_grade").AsString(EnumNaming.SnakeCase);
                Field<Level>("_level").AsString();
            }
        }
        """;

    /// <summary>Run reasons of the read step for outputs that are mappings (not filtered classes).</summary>
    private static List<IncrementalStepRunReason> MappingReasonsAfterEdit(
        Compilation original,
        Compilation edited
    ) => ReadReasons(RunAfterEdit(original, edited));

    private static GeneratorRunResult RunAfterEdit(Compilation original, Compilation edited) =>
        GeneratorHarness
            .Driver()
            .RunGenerators(original)
            .RunGenerators(edited)
            .GetRunResult()
            .Results.Single();

    /// <summary>The outputs of the diagnostics step; none when it never ran.</summary>
    private static List<IncrementalGeneratorRunStep> ReportingStepsOf(GeneratorRunResult result) =>
        result.TrackedSteps.TryGetValue(MappingPipeline.DiagnosticStep, out var steps)
            ? [.. steps]
            : [];

    private static List<IncrementalStepRunReason> ReadReasons(GeneratorRunResult result) =>
        result
            .TrackedSteps[MappingPipeline.ReadStep]
            .SelectMany(step => step.Outputs)
            .Where(output => output.Value is not null)
            .Select(output => output.Reason)
            .ToList();
}
