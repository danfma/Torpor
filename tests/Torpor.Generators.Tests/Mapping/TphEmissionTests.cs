using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Torpor.Generators.Mapping;
using static Torpor.Generators.Tests.Mapping.TphEmissionSources;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The code generated for table-per-hierarchy mappings (ADR-0034, Slice 3): it compiles without
/// warnings, its accessors resolve against the domain as it runs, and its registry names every type.
/// </summary>
public sealed class TphEmissionTests
{
    [Test]
    public async Task ADeepHierarchyGeneratesOnePersistenceThatCompilesAndVerifies()
    {
        var generated = Generate(LedgerDomain, LedgerMappings);

        await Assert.That(generated.Exception).IsNull();
        await Assert.That(generated.Diagnostics).IsEmpty();
        await Assert.That(generated.CompilerMessages).IsEmpty();
        await Assert.That(generated.Verify()).IsEqualTo("");

        await Assert.That(generated.Count("internal sealed class EntryPersistence")).IsEqualTo(1);
        await Assert.That(generated.Count("internal readonly struct EntrySnapshot")).IsEqualTo(1);
        await Assert.That(generated.Count("MovementPersistence")).IsEqualTo(0);
        await Assert.That(generated.Count("catalog.Add<")).IsEqualTo(1);

        foreach (var type in new[] { "Movement", "Credit", "InstallmentCredit", "Debit", "Marker" })
        {
            await Assert
                .That(
                    generated.Count(
                        $"catalog.AddSubclass<global::Shop.Entry, global::Shop.{type}>();"
                    )
                )
                .IsEqualTo(1);
        }
    }

    /// <summary>Canonical order: root columns, discriminator, then subtypes by mapping name.</summary>
    [Test]
    public async Task ShapeColumnsFollowTheCanonicalOrder()
    {
        var persistence = Generate(LedgerDomain, LedgerMappings).Persistence("EntryMapping");

        await Assert
            .That(persistence)
            .Contains(
                "new string[] { \"id\", \"tenant_id\", \"version\", \"reference\", \"fee\", \"kind\", "
                    + "\"credit_code\", \"origin_street\", \"origin_number\", \"note\", "
                    + "\"debit_code\", \"overdraft\", \"requested\", "
                    + "\"installments\", \"type_tag\", "
                    + "\"amount\", \"channel\" },"
            );

        await Assert.That(persistence).Contains("rootColumnCount: 5, discriminatorOrdinal: 5);");
    }

    [Test]
    public async Task EveryDiscriminatorKindAndVersionVariantCompilesAndVerifies()
    {
        var generated = Generate(KindsDomain, KindsMappings);

        await Assert.That(generated.Exception).IsNull();
        await Assert.That(generated.Diagnostics).IsEmpty();
        await Assert.That(generated.CompilerMessages).IsEmpty();
        await Assert.That(generated.Verify()).IsEqualTo("");
        await Assert.That(generated.Count("internal sealed class ")).IsGreaterThanOrEqualTo(6);

        await Assert
            .That(generated.Persistence("EventMapping"))
            .Contains("private const int DiscriminatorValue0 = 1;");

        await Assert
            .That(generated.Persistence("AccountMapping"))
            .Contains("private const char DiscriminatorValue1 = 's';");

        await Assert
            .That(generated.Persistence("FigureMapping"))
            .Contains("private static readonly int DiscriminatorValue0 = global::");

        await Assert
            .That(generated.Persistence("WorkerMapping"))
            .Contains("private static readonly string DiscriminatorValue0 = global::");

        await Assert
            .That(generated.Persistence("VoiceMapping"))
            .Contains("sink.AddWithDatabaseType(DiscriminatorValue0, \"shop.mood\");");
    }

    [Test]
    public async Task AnImmutableRootKeepsAnEmptySnapshot()
    {
        var generated = Generate(KindsDomain, KindsMappings);

        await Assert
            .That(generated.Persistence("EventMapping"))
            .Contains("internal readonly struct EventSnapshot { }");
    }

    /// <summary>
    /// An edit of one subclass mapping leaves every other hierarchy cached, one file per hierarchy
    /// as a project lays them out.
    /// </summary>
    [Test]
    public async Task AnEditOfOneSubclassLeavesTheOtherMappingsCached()
    {
        var files = OneFilePerHierarchy(KindsMappings);

        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(KindsDomain),
            files
        );

        var driver = GeneratorHarness.Driver().RunGenerators(compilation);

        var tree = compilation.SyntaxTrees.Single(candidate =>
            candidate.ToString().Contains("class SavingsMapping", StringComparison.Ordinal)
        );

        var edited = tree.ToString().Replace("Column(\"rate\")", "Column(\"interest\")");

        driver = driver.RunGenerators(
            compilation.ReplaceSyntaxTree(
                tree,
                tree.WithChangedText(SourceText.From(edited, Encoding.UTF8))
            )
        );

        var result = driver.GetRunResult().Results.Single();

        var reasons = result
            .TrackedSteps[MappingPipeline.ResolveStep]
            .SelectMany(step => step.Outputs)
            .Select(output => (Name: ((MappingResult)output.Value).Map?.EntityName, output.Reason))
            .Where(output => output.Name is not null)
            .ToDictionary(output => output.Name!, output => output.Reason);

        await Assert.That(result.Exception).IsNull();
        await Assert.That(reasons["Account"]).IsEqualTo(IncrementalStepRunReason.Modified);

        foreach (var untouched in new[] { "Event", "Ticket", "Figure", "Worker", "Voice" })
        {
            await Assert.That(reasons[untouched]).IsNotEqualTo(IncrementalStepRunReason.Modified);
        }
    }

    private const string Plain = "public enum Kind { @class, Other }";
    private const string Small = "public enum Kind : byte { @class, Other }";
    private const string Wide = "public enum Kind : ulong { @class, Other = ulong.MaxValue }";
    private const string Flags = "[Flags] public enum Kind { @class = 1, Other = 2 }";
    private const string SignedFlags = "[Flags] public enum Kind { @class = 1, All = -1 }";

    [Test]
    [Arguments(Plain, "", "Kind.Other")]
    [Arguments(Plain, ".AsInteger()", "Kind.@class")]
    [Arguments(Plain, ".AsString()", "Kind.@class")]
    [Arguments(Plain, ".AsNativeEnum(\"kind\")", "Kind.Other")]
    [Arguments(Small, ".AsInteger()", "(Kind)1")]
    [Arguments(Wide, ".AsString()", "Kind.Other")]
    [Arguments(Flags, ".AsInteger()", "Kind.@class | Kind.Other")]
    [Arguments(Flags, ".AsInteger()", "(Kind)0")]
    [Arguments(SignedFlags, ".AsInteger()", "(Kind)(-3)")]
    public async Task AnEnumDiscriminatorValueTheColumnStoresCompilesAndRegisters(
        string declaration,
        string storage,
        string value
    )
    {
        var generated = Generate(EnumDomain(declaration), EnumMappings(storage, value));

        await Assert.That(generated.Exception).IsNull();
        await Assert.That(generated.Diagnostics).IsEmpty();
        await Assert.That(generated.CompilerMessages).IsEmpty();
        await Assert.That(generated.Verify()).IsEqualTo("");

        // Registering reads Shape, so the static initialiser converts the value.
        await Assert.That(generated.Register).ThrowsNothing();
    }

    [Test]
    [Arguments(Plain, "", "(Kind)7", "(Shop.Kind)7 is not a value of Shop.Kind")]
    [Arguments(Plain, ".AsInteger()", "(Kind)(-5)", "(Shop.Kind)-5 is not a value of Shop.Kind")]
    [Arguments(Small, ".AsInteger()", "(Kind)200", "(Shop.Kind)200 is not a value of Shop.Kind")]
    [Arguments(
        Plain,
        ".AsString()",
        "(Kind)(-5)",
        "(Shop.Kind)-5 is not a declared member of Shop.Kind"
    )]
    [Arguments(
        Plain,
        ".AsNativeEnum(\"kind\")",
        "(Kind)7",
        "(Shop.Kind)7 is not a declared member of Shop.Kind"
    )]
    [Arguments(
        "public enum Kind : ulong { @class, Other }",
        ".AsString()",
        "(Kind)ulong.MaxValue",
        "(Shop.Kind)18446744073709551615 is not a declared member of Shop.Kind"
    )]
    [Arguments(
        Flags,
        ".AsInteger()",
        "(Kind)5",
        "(Shop.Kind)5 has bits Shop.Kind does not declare"
    )]
    public async Task AnEnumDiscriminatorValueTheColumnCannotStoreIsRefusedAtItsCall(
        string declaration,
        string storage,
        string value,
        string reason
    )
    {
        var mappings = EnumMappings(storage, value);

        var generated = Generate(EnumDomain(declaration), mappings);

        await Assert.That(generated.Exception).IsNull();
        await AssertRefused(generated, mappings, reason);
    }

    [Test]
    public async Task AnEnumDiscriminatorValueOfAConcreteRootIsRefusedAtItsCall()
    {
        var domain = $$"""
            namespace Shop;
            {{Plain}}
            public class Entry { private System.Guid _id; public System.Guid Id => _id; }
            """;

        const string mappings = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class EntryMapping : ClassMapping<Entry>
            {
                public EntryMapping()
                {
                    Table("entries");
                    Id<System.Guid>("_id");
                    Discriminator<Kind>("kind");
                    DiscriminatorValue((Kind)7);
                }
            }
            """;

        var generated = Generate(domain, mappings);

        await Assert.That(generated.Exception).IsNull();
        await AssertRefused(generated, mappings, "(Shop.Kind)7 is not a value of Shop.Kind");
    }

    private static async Task AssertRefused(Generated generated, string mappings, string reason)
    {
        var refusal = generated.Refusals.Single();
        var call = refusal.Location.SourceSpan;

        await Assert.That(refusal.Id).IsEqualTo("TORP0169");
        await Assert.That(refusal.GetMessage(CultureInfo.InvariantCulture)).Contains(reason);

        await Assert
            .That(mappings.Substring(call.Start, call.Length))
            .StartsWith("DiscriminatorValue(");

        await Assert.That(generated.Count("class EntryPersistence")).IsEqualTo(0);
    }

    private static string EnumDomain(string declaration) => $$"""
        using System;
        namespace Shop;
        {{declaration}}
        public abstract class Entry { private Guid _id; public Guid Id => _id; }
        public sealed class Card : Entry { }
        """;

    private static string EnumMappings(string storage, string value) => $$"""
        using Shop;
        using Torpor.Mapping;
        namespace Shop.Persistence;
        public sealed class EntryMapping : ClassMapping<Entry>
        {
            public EntryMapping()
            {
                Table("entries");
                Id<System.Guid>("_id");
                Discriminator<Kind>("kind"){{storage}};
            }
        }
        public sealed class CardMapping : SubclassMapping<Card>
        {
            public CardMapping()
            {
                DiscriminatorValue({{value}});
            }
        }
        """;

    /// <summary>Splits mappings at each root, keeping the header of the file in every part.</summary>
    private static string[] OneFilePerHierarchy(string mappings)
    {
        const string declaration = "public sealed class ";

        var parts = mappings.Split(declaration);
        var files = new List<string>();

        foreach (var part in parts.Skip(1))
        {
            if (part.Contains(": ClassMapping<", StringComparison.Ordinal))
            {
                files.Add(parts[0] + declaration + part);
            }
            else
            {
                files[files.Count - 1] += declaration + part;
            }
        }

        return [.. files];
    }

    private static Generated Generate(string domain, string mappings)
    {
        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(domain),
            mappings
        );

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return new Generated(domain, driver.GetRunResult(), output);
    }

    private sealed class Generated(string domain, GeneratorDriverRunResult run, Compilation output)
    {
        public Exception? Exception => run.Results.Single().Exception;

        /// <summary>The warnings and errors of the generator; the JSON mapping reports an information.</summary>
        public IEnumerable<string> Diagnostics =>
            run
                .Diagnostics.Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString());

        public IEnumerable<string> CompilerMessages =>
            output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString());

        public string Verify() =>
            PersistenceVerification.Problems(
                GeneratorHarness.CompileDomainAssembly(domain),
                GeneratorHarness.Emit(output)
            );

        /// <summary>The warnings and errors of the generator, as diagnostics.</summary>
        public IEnumerable<Diagnostic> Refusals =>
            run.Diagnostics.Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning);

        /// <summary>Runs the registry's <c>AddTo</c> against the code as it runs.</summary>
        public void Register() =>
            PersistenceVerification.Register(
                GeneratorHarness.CompileDomainAssembly(domain),
                GeneratorHarness.Emit(output)
            );

        public string Persistence(string mapping) =>
            run
                .GeneratedTrees.Single(tree =>
                    tree.FilePath.EndsWith($"{mapping}.g.cs", StringComparison.Ordinal)
                )
                .ToString();

        public int Count(string text) =>
            run.GeneratedTrees.Sum(tree =>
                tree.ToString().Split([text], StringSplitOptions.None).Length - 1
            );
    }
}
