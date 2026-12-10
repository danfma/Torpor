using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Contexts.Queries.Signatures;
using Torpor.Generators.Pipeline;
using Torpor.Generators.Tests.Mapping;

namespace Torpor.Generators.Tests.Contexts;

public sealed class QueryKindDispatchTests
{
    [Test]
    public async Task BindingAndEmissionAskTheMethodsKindRatherThanAssumeASignatureQuery()
    {
        var compilation = ContextHarness.Compilation(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart("public partial ValueTask<long> CountEvery();")
        );

        var driver = CSharpGeneratorDriver
            .Create(
                [
                    new ProbeContextGenerator(
                        new QueryKinds([new ProbeQueryKind()])
                    ).AsSourceGenerator(),
                ],
                parseOptions: (CSharpParseOptions)compilation.SyntaxTrees.First().Options
            )
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        await Assert
            .That(ContextHarness.ContextSourceOf(driver.GetRunResult(), "TradingSession"))
            .Contains("ValueTask.FromResult(42L)");

        await Assert.That(diagnostics).IsEmpty();
        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AQueryKindComparesByValueInsideTheReadModel()
    {
        var (run, _) = ContextHarness.Run(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart("public partial ValueTask<long> CountEvery();")
        );

        var method = run
            .Results.Single()
            .TrackedSteps[ContextPipeline.ReadStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Value)
            .OfType<ContextDeclaration>()
            .Single()
            .Parts.SelectMany(part => part.Methods)
            .Single();

        await Assert
            .That(method.Equals(method with { Kind = new SignatureQueryKind().Key }))
            .IsTrue();

        await Assert.That(method.Equals(method with { Kind = new ProbeQueryKind().Key })).IsFalse();
    }

    [Test]
    [Arguments("")]
    [Arguments("[Probe]")]
    public async Task TheRegistryStopsAtTheFirstAcceptingKind(string attributes)
    {
        var (method, syntax, _) = MethodOf(attributes);

        var kinds = new QueryKinds([
            new SignatureQueryKind(),
            new ProbeQueryKind(RecognisedAttribute: "ProbeAttribute"),
            new ProbeQueryKind(FailOnEligibility: true),
        ]);

        var eligibility = kinds.EligibilityOf(method, syntax, default);

        await Assert
            .That(eligibility.Kind)
            .IsEqualTo(attributes.Length == 0 ? "signature" : "probe");

        await Assert.That(eligibility.Diagnostic is null).IsTrue();
    }

    [Test]
    [Arguments("[Probe]", null)]
    [Arguments("[Probe, Other]", "Other")]
    [Arguments("[Missing]", null)]
    public async Task TheRegistryIgnoresRecognisedAndUnresolvedAttributesWhenSettingAside(
        string attributes,
        string? diagnosticAttribute
    )
    {
        var (method, syntax, _) = MethodOf(attributes);

        var kinds = new QueryKinds([
            new SignatureQueryKind(),
            new ProbeQueryKind(false, "ProbeAttribute"),
        ]);

        var eligibility = kinds.EligibilityOf(method, syntax, default);

        await Assert.That(eligibility.Kind is null).IsTrue();

        if (diagnosticAttribute is null)
        {
            await Assert.That(eligibility.Diagnostic is null).IsTrue();

            return;
        }

        var diagnostic = eligibility.Diagnostic!.ToDiagnostic();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0097");

        await Assert
            .That(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .Contains("[Other]");

        await Assert.That(diagnostic.Location.SourceTree).IsSameReferenceAs(syntax.SyntaxTree);

        await Assert
            .That(
                diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan)
            )
            .IsEqualTo("Other");
    }

    [Test]
    [Arguments("ref")]
    [Arguments("in")]
    [Arguments("out")]
    public async Task QueryAndMemberReadersUseOneByReferenceOverloadIdentity(string modifier)
    {
        var (run, _) = ContextHarness.Run(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(
                $"public partial ValueTask<long> CountEvery({modifier} int status);"
            )
        );

        var part = run
            .Results.Single()
            .TrackedSteps[ContextPipeline.ReadStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Value)
            .OfType<ContextDeclaration>()
            .Single()
            .Parts.Single(part => part.Name == "OrderRepository");

        var method = part.Methods.Single();
        var member = part.Members.Single(member => member.Name == method.Name);
        var queryMember = RepositoryMember.Of(method);

        await Assert.That(queryMember.Parameters).IsEqualTo(member.Parameters);
        await Assert.That(queryMember.Accessibility).IsEqualTo("public");
        await Assert.That(method.Parameters.Single().TypeIdentity).IsEqualTo("&System.Int32");
    }

    [Test]
    public async Task EligibilityFactoriesCannotConstructAnAmbiguousIgnoredResult()
    {
        await Assert
            .That(() => QueryEligibility.Accepted(null!))
            .Throws<System.ArgumentException>();

        await Assert
            .That(() => QueryEligibility.SetAside(null!))
            .Throws<System.ArgumentNullException>();
    }

    [Test]
    public async Task AnUnknownQueryKindNamesItsKey()
    {
        var kinds = new QueryKinds([new SignatureQueryKind()]);

        await Assert
            .That(() => kinds.Of("missing-kind"))
            .Throws<System.InvalidOperationException>()
            .WithMessage("Unknown query kind 'missing-kind'.");
    }

    [Test]
    public async Task AQueryMemberStoresAccessibilityRatherThanAllModifiers()
    {
        var (method, syntax, compilation) = MethodOf("");

        var query = new SignatureQueryKind().Read(
            method,
            syntax,
            compilation,
            System.Threading.CancellationToken.None
        ) with
        {
            Modifiers = "public new",
        };

        await Assert.That(RepositoryMember.Of(query).Accessibility).IsEqualTo("public");
    }

    [Test]
    public async Task ARefusedQueryRequiresARefusalAndKeepsItsSnapshot()
    {
        var (method, syntax, compilation) = MethodOf("");

        var query = new SignatureQueryKind().Read(
            method,
            syntax,
            compilation,
            System.Threading.CancellationToken.None
        );

        await Assert.That(() => BoundQuery.Refused(query, [])).Throws<System.ArgumentException>();

        var diagnostic = PipelineDiagnostic.Of(
            ContextDiagnostics.NotARepositoryQuery,
            query.Identifier,
            query.Name,
            "a test refusal"
        );

        var refusals = new System.Collections.Generic.List<PipelineDiagnostic> { diagnostic };
        var bound = BoundQuery.Refused(query, refusals);
        refusals.Clear();

        await Assert.That(bound.Plan is null).IsTrue();
        await Assert.That(bound.Refusals.Count).IsEqualTo(1);

        var planned = BoundQuery.Planned(query, new ProbeQueryPlan());

        await Assert.That(planned.Plan is not null).IsTrue();
        await Assert.That(planned.Refusals).IsEmpty();

        await Assert
            .That(() => BoundQuery.Planned(query, null!))
            .Throws<System.ArgumentNullException>();
    }

    private static (
        IMethodSymbol Method,
        MethodDeclarationSyntax Syntax,
        Compilation Compilation
    ) MethodOf(string attributes)
    {
        var source = ContextSources.PersistenceFile(
            $$"""
            public sealed class ProbeAttribute : Attribute;
            public sealed class OtherAttribute : Attribute;

            public partial class OrderRepository
            {
                {{attributes}}
                public partial ValueTask<long> CountEvery();
            }
            """
        );

        var compilation = ContextHarness.Compilation(source);
        var tree = GeneratorHarness.SourceTrees(compilation).Last();
        var syntax = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var method = (IMethodSymbol)compilation.GetSemanticModel(tree).GetDeclaredSymbol(syntax)!;

        return (method, syntax, compilation);
    }
}
