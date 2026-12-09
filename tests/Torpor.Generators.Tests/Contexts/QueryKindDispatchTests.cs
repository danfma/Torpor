using System.Linq;
using System.Threading.Tasks;
using Torpor.Generators.Contexts;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Contexts.Emission;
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
                                            Kind = new ProbeQueryKind(),
                                        }
                                    )
                                ),
                            },
                        }
                        : aggregate
                )
            ),
        };

        var binding = ContextBinder.Bind(redirected);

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

        await Assert.That(method.Equals(method with { Kind = new SignatureQueryKind() })).IsTrue();

        await Assert.That(method.Equals(method with { Kind = new ProbeQueryKind() })).IsFalse();
    }
}
