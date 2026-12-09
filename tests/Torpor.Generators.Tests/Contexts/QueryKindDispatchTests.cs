using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Torpor.Generators.Contexts;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Contexts.Emission;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Contexts.Queries.Signatures;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Tests.Contexts;

public sealed class QueryKindDispatchTests
{
    [Test]
    public async Task BindingAndEmissionAskTheMethodsKindRatherThanAssumeASignatureQuery()
    {
        var (run, _) = ContextHarness.Run(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart("public partial ValueTask<long> CountEvery();")
        );

        var selection = run
            .Results.Single()
            .TrackedSteps[ContextPipeline.SelectStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Value)
            .OfType<ContextSelection>()
            .Single();

        var redirected = selection with
        {
            Aggregates = EquatableArray.From(
                selection.Aggregates.Select(aggregate =>
                    aggregate.Part is { } part
                        ? aggregate with
                        {
                            Part = part with
                            {
                                Methods = EquatableArray.From(
                                    part.Methods.Select(method =>
                                        method with
                                        {
                                            Kind = new ProbeQueryKind().Key,
                                        }
                                    )
                                ),
                            },
                        }
                        : aggregate
                )
            ),
        };

        var binding = ContextBinder.Bind(redirected, new QueryKinds([new ProbeQueryKind()]));

        var query = binding
            .Context!.Repositories.SelectMany(repository => repository.Queries)
            .Single();

        await Assert.That(query.Plan is ProbeQueryPlan).IsTrue();

        await Assert
            .That(ContextEmitter.Emit(binding.Context))
            .Contains("ValueTask.FromResult(42L)");

        await Assert.That(binding.Diagnostics).IsEmpty();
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
        var (method, syntax) = MethodOf(attributes);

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
        var (method, syntax) = MethodOf(attributes);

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

    private static (IMethodSymbol Method, MethodDeclarationSyntax Syntax) MethodOf(
        string attributes
    )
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
        var tree = compilation.SyntaxTrees.Last();
        var syntax = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        var method = (IMethodSymbol)compilation.GetSemanticModel(tree).GetDeclaredSymbol(syntax)!;

        return (method, syntax);
    }
}
