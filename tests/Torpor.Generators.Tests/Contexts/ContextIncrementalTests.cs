using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Contexts;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>What re-emits a session context, and what leaves it cached (ADR-0023, slice 1).</summary>
public sealed class ContextIncrementalTests
{
    private const string Cached = nameof(IncrementalStepRunReason.Cached);

    private const string Modified = nameof(IncrementalStepRunReason.Modified);

    private const string Unchanged = nameof(IncrementalStepRunReason.Unchanged);

    /// <summary>A second context, which lists customers only.</summary>
    private const string DirectorySession = """
        using Shop;
        using Torpor.Contexts;

        namespace Shop.Persistence;

        [Aggregate(typeof(Customer))]
        public sealed partial class DirectorySession;
        """;

    /// <summary>A context that lists a child of an owning collection, which is a warning (TORP0075).</summary>
    private const string ListedChild = """
        using Shop;
        using Torpor.Contexts;

        namespace Shop.Persistence;

        [Aggregate(typeof(OrderLine))]
        public sealed partial class Ledger;
        """;

    private const string CountByQuantity =
        "public partial ValueTask<long> CountByQuantity(long quantity);";

    [Test]
    public async Task APartialMethodAddedToARepositoryPartInAnotherFileReEmitsTheContext()
    {
        var compilation = ContextHarness.Compilation(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart("")
        );

        var edited = ContextHarness.WithFile(
            compilation,
            2,
            ContextSources.OrderRepositoryPart(
                "public partial ValueTask<long> CountByStatus(OrderStatus status);"
            )
        );

        var before = ContextHarness.ContextSourceOf(
            ContextHarness.RunAfterEdit(compilation, compilation),
            "TradingSession"
        );

        var result = ContextHarness.RunAfterEdit(compilation, edited);
        var after = ContextHarness.ContextSourceOf(result, "TradingSession");

        await Assert.That(before).Contains("sealed partial class OrderRepository");
        await Assert.That(before).DoesNotContain("CountByStatus");

        await Assert
            .That(after)
            .Contains("partial global::System.Threading.Tasks.ValueTask<long> CountByStatus(");

        await Assert.That(ReasonsOf(result, ContextPipeline.ReadStep)).IsEqualTo(Modified);
        await Assert.That(ReasonsOf(result, ContextPipeline.EmitStep)).IsEqualTo(Modified);
    }

    [Test]
    public async Task ARepositoryPartDeclaredForTheFirstTimeReEmitsTheContext()
    {
        var compilation = ContextHarness.Compilation(ContextSources.TradingSession);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                ContextSources.OrderRepositoryPart(""),
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options,
                "Part.cs"
            )
        );

        var before = ContextHarness.ContextSourceOf(
            ContextHarness.RunAfterEdit(compilation, compilation),
            "TradingSession"
        );

        var result = ContextHarness.RunAfterEdit(compilation, edited);
        var after = ContextHarness.ContextSourceOf(result, "TradingSession");

        await Assert.That(before).Contains("public sealed partial class OrderRepository");
        await Assert.That(after).DoesNotContain("public sealed partial class OrderRepository");
        await Assert.That(after).Contains("sealed partial class OrderRepository");
        await Assert.That(ReasonsOf(result, ContextPipeline.EmitStep)).IsEqualTo(Modified);
    }

    [Test]
    public async Task AnUnrelatedFileLeavesTheContextCached()
    {
        var compilation = ContextHarness.Compilation(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(CountByQuantity)
        );

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                "namespace Other; public sealed class Unrelated : System.Exception { }",
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options,
                "Unrelated.cs"
            )
        );

        var result = ContextHarness.RunAfterEdit(compilation, edited);

        // The attribute's transform runs again on any change of the compilation and gives an equal
        // declaration; nothing after it runs.
        await Assert.That(ReasonsOf(result, ContextPipeline.ReadStep)).IsEqualTo(Unchanged);
        await Assert.That(ReasonsOf(result, ContextPipeline.SelectStep)).IsEqualTo(Cached);
        await Assert.That(ReasonsOf(result, ContextPipeline.EmitStep)).IsEqualTo(Cached);
    }

    [Test]
    public async Task AnEditOfAnEntityTheContextDoesNotListReEmitsNothingOfIt()
    {
        var compilation = ContextHarness.Compilation(DirectorySession);

        var edited = ContextHarness.WithFile(
            compilation,
            0,
            ContextSources.Mappings.Replace("""Field<long>("_quantity");""", "")
        );

        var result = ContextHarness.RunAfterEdit(compilation, edited);

        await Assert
            .That(ContextHarness.ReasonsOf(result, ContextPipeline.SelectStep, "DirectorySession"))
            .IsEqualTo(Unchanged);

        await Assert
            .That(ContextHarness.ReasonsOf(result, ContextPipeline.EmitStep, "DirectorySession"))
            .IsEqualTo(Cached);
    }

    [Test]
    public async Task AnEditOfAListedEntitysColumnReEmitsThatContextOnly()
    {
        var compilation = ContextHarness.Compilation(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(CountByQuantity),
            DirectorySession
        );

        var edited = ContextHarness.WithFile(
            compilation,
            0,
            ContextSources.Mappings.Replace("""Field<long>("_quantity");""", "")
        );

        var result = ContextHarness.RunAfterEdit(compilation, edited);

        await Assert.That(ReasonsOf(result, ContextPipeline.SelectStep)).IsEqualTo(Modified);
        await Assert.That(ReasonsOf(result, ContextPipeline.EmitStep)).IsEqualTo(Modified);

        await Assert
            .That(ContextHarness.ReasonsOf(result, ContextPipeline.SelectStep, "DirectorySession"))
            .IsEqualTo(Unchanged);

        await Assert
            .That(ContextHarness.ReasonsOf(result, ContextPipeline.EmitStep, "DirectorySession"))
            .IsEqualTo(Cached);
    }

    [Test]
    public async Task AnEditThatMovesNothingOfTheContextReadsItAgainAndKeepsItsFile()
    {
        var compilation = ContextHarness.Compilation(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(CountByQuantity)
        );

        var edited = ContextHarness.WithFile(
            compilation,
            1,
            ContextSources.TradingSession + "\n// edited\n"
        );

        var result = ContextHarness.RunAfterEdit(compilation, edited);

        // The declaration names the tree it was read from, so it is another value; what it
        // produces is the same file, which is not added again.
        await Assert.That(ReasonsOf(result, ContextPipeline.ReadStep)).IsEqualTo(Modified);
        await Assert.That(ReasonsOf(result, ContextPipeline.EmitStep)).IsEqualTo(Unchanged);
        await Assert.That(ReasonsOf(result, ContextPipeline.FileStep)).IsEqualTo(Cached);
    }

    [Test]
    public async Task ADiagnosticIsReportedAgainInTheNewTreeOfItsFileEvenWhenItsSpanDidNotMove()
    {
        var compilation = ContextHarness.Compilation(ListedChild);
        var edited = ContextHarness.WithFile(compilation, 1, ListedChild + "\n// edited\n");

        var result = ContextHarness.RunAfterEdit(compilation, edited);
        var location = result.Diagnostics.Single().Location;

        await Assert.That(edited.SyntaxTrees.Contains(location.SourceTree!)).IsTrue();

        await Assert
            .That(location.SourceTree!.GetText().ToString(location.SourceSpan))
            .IsEqualTo("Aggregate(typeof(OrderLine))");

        await Assert
            .That(ContextHarness.ReasonsOf(result, ContextPipeline.FileStep, "Ledger"))
            .IsEqualTo(Unchanged);
    }

    [Test]
    public async Task ADiagnosticOfARepositoryPartInAnotherFileFollowsAnEditOfThatFile()
    {
        var part = ContextSources.OrderRepositoryPart(
            "public partial ValueTask<long> Tally(string colour);"
        );

        var compilation = ContextHarness.Compilation(ContextSources.TradingSession, part);
        var edited = ContextHarness.WithFile(compilation, 2, part + "\n// edited\n");

        var result = ContextHarness.RunAfterEdit(compilation, edited);
        var diagnostic = result.Diagnostics.Single();
        var location = diagnostic.Location;

        // Nothing the declaration holds as text changed: only the tree of the part's file did, and
        // the attribute's file is untouched.
        await Assert.That(diagnostic.Id).IsEqualTo("TORP0080");
        await Assert.That(edited.SyntaxTrees.ElementAt(2)).IsSameReferenceAs(location.SourceTree);

        await Assert
            .That(location.SourceTree!.GetText().ToString(location.SourceSpan))
            .IsEqualTo("string colour");

        await Assert.That(ReasonsOf(result, ContextPipeline.ReadStep)).IsEqualTo(Modified);
        await Assert.That(ReasonsOf(result, ContextPipeline.FileStep)).IsEqualTo(Unchanged);
    }

    [Test]
    public async Task AnUnrelatedFileLeavesADiagnosticCachedInATreeTheCompilationStillHolds()
    {
        var compilation = ContextHarness.Compilation(ListedChild);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                "namespace Other; public sealed class Unrelated : System.Exception { }",
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options,
                "Unrelated.cs"
            )
        );

        var result = ContextHarness.RunAfterEdit(compilation, edited);
        var location = result.Diagnostics.Single().Location;

        var reasons = result
            .TrackedSteps[ContextPipeline.DiagnosticStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason);

        await Assert.That(string.Join(",", reasons)).IsEqualTo(Cached);
        await Assert.That(edited.SyntaxTrees.Contains(location.SourceTree!)).IsTrue();
    }

    [Test]
    public async Task AnUnrelatedEditLeavesASelectNewQueryCached()
    {
        var compilation = ContextHarness.Compilation(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                "[Query(\"from o in Orders select new Page(o.Priority)\")] public partial ValueTask<IList<Page>> Pages();"
            ),
            "#nullable enable\nnamespace Shop;\npublic sealed record Page(int Priority);"
        );

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                "class Unrelated;",
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options
            )
        );

        var result = ContextHarness.RunAfterEdit(compilation, edited);

        await Assert
            .That(ContextHarness.ContextSourceOf(result, "TradingSession"))
            .Contains("SetResultTransformer");

        await Assert.That(ReasonsOf(result, ContextPipeline.EmitStep)).IsEqualTo(Cached);
    }

    /// <summary>The run reasons a step gave for the trading context.</summary>
    private static string ReasonsOf(GeneratorRunResult result, string step) =>
        ContextHarness.ReasonsOf(result, step, "TradingSession");
}
