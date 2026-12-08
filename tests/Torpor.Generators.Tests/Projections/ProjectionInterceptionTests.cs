using System;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Sessions.Queries;

namespace Torpor.Generators.Tests.Projections;

/// <summary>
/// How a <c>Transformers.AliasToBean&lt;T&gt;()</c> call is replaced (ADR-0006, Decision 7): a
/// <c>file</c> projection per <c>T</c> and a <c>file</c> interceptor with one location per call
/// site, in namespace <c>Torpor.Generated</c>.
/// </summary>
public sealed partial class ProjectionInterceptionTests
{
    [Test]
    public async Task ACallNamingAConcreteClassIsInterceptedAndCompilesClean()
    {
        var (run, output) = ProjectionHarness.Run(ShopDtos.Domain, ShopDtos.SummaryCall);

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo("");
        await Assert.That(ProjectionHarness.Problems(output)).IsEqualTo("");

        var projection = GeneratedProjection.Behind(ProjectionHarness.LoadCompiled(output));

        await Assert.That(projection.TypeName).Contains("OrderSummaryProjection");
    }

    /// <summary>The same sources without the generator: the call reaches the method that throws.</summary>
    [Test]
    public async Task WithoutTheGeneratorTheCallThrowsNamingTheWaysOut()
    {
        var assembly = ProjectionHarness.LoadCompiled(
            ProjectionHarness.Compilation(ShopDtos.Domain, ShopDtos.SummaryCall)
        );

        await Assert
            .That(() => GeneratedProjection.Behind(assembly))
            .Throws<NotSupportedException>()
            .WithMessageContaining("Shop.OrderSummary")
            .And.WithMessageContaining("ResultTransformer<T>.Generated<TProjection>()")
            .And.WithMessageContaining("generator did not run in the project that makes the call");
    }

    /// <summary>
    /// The interceptor is not generic although the call is: it has the signature of the constructed
    /// call, so it returns the transformer of one concrete projection.
    /// </summary>
    [Test]
    public async Task TheInterceptorIsANonGenericFileMethodInTorporGenerated()
    {
        var (run, _) = ProjectionHarness.Run(ShopDtos.Domain, ShopDtos.SummaryCall);
        var text = ProjectionHarness.GeneratedText(run);

        await Assert.That(text).Contains("namespace Torpor.Generated");
        await Assert.That(text).Contains("file static class OrderSummaryInterceptors");
        await Assert.That(text).Contains("file readonly struct OrderSummaryProjection");
        await Assert
            .That(text)
            .Contains(
                "public static global::Torpor.Sessions.Queries.ResultTransformer<global::Shop.OrderSummary> AliasToBean() =>"
            );
        await Assert.That(text).Contains("file sealed class InterceptsLocationAttribute");
    }

    [Test]
    public async Task CallSitesOfOneTypeShareOneProjectionAndOneInterceptorMethod()
    {
        const string more = """
            using Torpor.Sessions.Queries;

            namespace Shop;

            public static class MoreCalls
            {
                public static object First() => Transformers.AliasToBean<OrderSummary>();

                public static object Second() =>
                    global::Torpor.Sessions.Queries.Transformers.AliasToBean<Shop.OrderSummary>();
            }
            """;

        var (run, output) = ProjectionHarness.Run(ShopDtos.Domain, ShopDtos.SummaryCall, more);
        var text = ProjectionHarness.GeneratedText(run);

        await Assert.That(ProjectionHarness.Problems(output)).IsEqualTo("");
        await Assert.That(run.GeneratedTrees.Length).IsEqualTo(1);
        await Assert.That(Occurrences(text, "IProjection<global::Shop.OrderSummary>")).IsEqualTo(1);
        await Assert.That(Occurrences(text, " AliasToBean() =>")).IsEqualTo(1);
        await Assert.That(InterceptsLocation().Count(text)).IsEqualTo(3);
    }

    /// <summary>
    /// NRT is behaviour: <c>PageItem&lt;string&gt;</c> rejects NULL and
    /// <c>PageItem&lt;string?&gt;</c> reads it, so each annotation gets its projection, and each
    /// interceptor carries its call's exact annotations (no nullability warning).
    /// </summary>
    [Test]
    public async Task ATypeArgumentsNullabilityGivesTwoProjections()
    {
        const string pages = """
            using Torpor.Sessions.Queries;

            namespace Shop;

            public sealed record PageItem<TValue>(TValue Value);

            public static class Calls
            {
                public static object Strict() => Transformers.AliasToBean<PageItem<string>>();

                public static object Lenient() => Transformers.AliasToBean<PageItem<string?>>();
            }
            """;

        var (run, output) = ProjectionHarness.Run(pages);

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo("");
        await Assert.That(ProjectionHarness.Problems(output)).IsEqualTo("");
        await Assert.That(run.GeneratedTrees.Length).IsEqualTo(2);

        var assembly = ProjectionHarness.LoadCompiled(output);
        var strict = GeneratedProjection.Behind(assembly, "Strict");
        var lenient = GeneratedProjection.Behind(assembly, "Lenient");

        await Assert
            .That(lenient.Read(("value", null)).ToString())
            .IsEqualTo("PageItem { Value =  }");

        await Assert
            .That(() => strict.Read(("value", null)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Column 'value' is NULL but member 'Value'");
    }

    /// <summary>
    /// A test project that sees the application's internals compiles the same projection again:
    /// <c>file</c> types never conflict (no <c>CS0433</c>).
    /// </summary>
    [Test]
    public async Task AnAssemblyThatSeesAnothersInternalsGeneratesTheSameProjectionWithoutConflict()
    {
        const string friend = """
            [assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Shop.Tests")]
            """;

        var (_, application) = ProjectionHarness.Run(
            ProjectionHarness.Compilation(
                "Shop.App",
                [],
                ShopDtos.Domain,
                ShopDtos.SummaryCall,
                friend
            )
        );

        const string tests = """
            using Torpor.Sessions.Queries;

            namespace Shop.Tests;

            public static class Calls
            {
                public static object Transformer() => Transformers.AliasToBean<Shop.OrderSummary>();
            }
            """;

        var (run, output) = ProjectionHarness.Run(
            ProjectionHarness.Compilation("Shop.Tests", [application.ToMetadataReference()], tests)
        );

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo("");
        await Assert.That(ProjectionHarness.Problems(application)).IsEqualTo("");
        await Assert.That(ProjectionHarness.Problems(output)).IsEqualTo("");
        await Assert.That(run.GeneratedTrees.Length).IsEqualTo(1);
    }

    [Test]
    public async Task NameofIsNotACallAndGeneratesNothing()
    {
        const string named = """
            using Torpor.Sessions.Queries;

            namespace Shop;

            public static class Calls
            {
                public static string Name() => nameof(Transformers.AliasToBean);
            }
            """;

        var (run, output) = ProjectionHarness.Run(named);

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo("");
        await Assert.That(ProjectionHarness.Problems(output)).IsEqualTo("");
        await Assert.That(run.GeneratedTrees.Length).IsEqualTo(0);
    }

    /// <summary>Another method named <c>AliasToBean</c> is not Torpor's.</summary>
    [Test]
    public async Task AnotherAliasToBeanIsLeftAlone()
    {
        const string other = """
            namespace Shop;

            public static class Transformers
            {
                public static object AliasToBean<T>() => typeof(T);
            }

            public static class Calls
            {
                public static object Transformer() => Transformers.AliasToBean<string>();
            }
            """;

        var (run, _) = ProjectionHarness.Run(other);

        await Assert.That(ProjectionHarness.ReportedIds(run)).IsEqualTo("");
        await Assert.That(run.GeneratedTrees.Length).IsEqualTo(0);
    }

    [Test]
    public async Task AnEditElsewhereLeavesAProjectionsSourceUnchanged()
    {
        var compilation = ProjectionHarness.Compilation(ShopDtos.Domain, ShopDtos.SummaryCall);
        var driver = ProjectionHarness.Driver().RunGenerators(compilation);

        var edited = compilation.AddSyntaxTrees(
            Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(
                "namespace Other; public sealed class Unrelated { }",
                (Microsoft.CodeAnalysis.CSharp.CSharpParseOptions)
                    compilation.SyntaxTrees.First().Options,
                "/src/Shop.App/Unrelated.cs"
            )
        );

        var result = driver.RunGenerators(edited).GetRunResult().Results.Single();

        var reasons = result
            .TrackedSteps[Torpor.Generators.Projections.ProjectionGenerator.ProjectionStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Reason)
            .ToArray();

        await Assert.That(reasons.Length).IsEqualTo(1);
        await Assert
            .That(
                reasons.All(reason =>
                    reason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
                )
            )
            .IsTrue();
    }

    private static int Occurrences(string text, string value) =>
        text.Split(value, StringSplitOptions.None).Length - 1;

    [GeneratedRegex(@"InterceptsLocation\(\d+, ""[^""]+""\)\]")]
    private static partial Regex InterceptsLocation();
}
