using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

public sealed class RefusedRepositoryTests
{
    [Test]
    [Arguments("Order", "")]
    [Arguments("Customer", ", Repository = \"OrderRepository\"")]
    [Arguments("Order", ", Property = \"OtherOrders\", Repository = \"OtherRepository\"")]
    public async Task ARefusedPartReservesItsNamesAndIsEmittedOnce(
        string secondEntity,
        string repositoryName
    )
    {
        var source = ContextSources.PersistenceFile(
            $$"""
            [Aggregate(typeof(Order))]
            [Aggregate(typeof({{secondEntity}}){{repositoryName}})]
            public sealed partial class TradingSession
            {
                public partial record OrderRepository
                {
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(source);
        var diagnostics = ContextHarness.Reported(source);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert
            .That(diagnostics.Count(diagnostic => diagnostic.Id == "TORP0074"))
            .IsEqualTo(1);

        await Assert
            .That(diagnostics.Count(diagnostic => diagnostic.Id == "TORP0099"))
            .IsEqualTo(1);

        if (repositoryName.Contains("OtherRepository", StringComparison.Ordinal))
        {
            await Assert
                .That(
                    diagnostics
                        .Single(diagnostic => diagnostic.Id == "TORP0074")
                        .GetMessage(CultureInfo.InvariantCulture)
                )
                .Contains("are the same entity");
        }

        await Assert
            .That(generated.Split("partial record OrderRepository").Length - 1)
            .IsEqualTo(1);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("partial record", "it is a record")]
    [Arguments("abstract partial class", "it is abstract")]
    public async Task EveryEligibleMethodOfARefusedPartHasANamedThrowingBody(
        string kind,
        string reason
    )
    {
        var part = ContextSources.PersistenceFile(
            $$"""
            public sealed partial class TradingSession
            {
                public {{kind}} OrderRepository
                {
                    public partial ValueTask<long> CountAll();
                    public partial ValueTask<IList<Order>> FindAll();
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        foreach (var method in new[] { "CountAll", "FindAll" })
        {
            await Assert
                .That(ContextHarness.ImplementationOf(generated, method))
                .Contains(
                    $"throw new global::System.NotSupportedException(\"TradingSession.OrderRepository.{method} was not generated: TORP0099: {reason}.\")"
                );
        }

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AnUnmappedAggregateDoesNotEmitStubsForItsUnsupportedPart()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Person))]
            public sealed partial class TradingSession
            {
                public partial record PersonRepository
                {
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(source);
        var diagnostics = ContextHarness.Reported(source);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert.That(diagnostics.Single().Id).IsEqualTo("TORP0073");
        await Assert.That(generated).DoesNotContain("partial record PersonRepository");
        await Assert.That(generated).DoesNotContain("NotSupportedException");

        await Assert
            .That(
                output
                    .GetDiagnostics()
                    .Count(diagnostic =>
                        diagnostic.Severity == DiagnosticSeverity.Error
                        && diagnostic
                            .Location.GetLineSpan()
                            .Path.EndsWith(".g.cs", StringComparison.Ordinal)
                    )
            )
            .IsEqualTo(0);
    }

    [Test]
    public async Task ASharedSourceBaseReplacementIsRefusedOnEachRepository()
    {
        var part = ContextSources.PersistenceFile(
            """
            public class RepositoryOrigin
            {
                protected ISession Session => throw new NotSupportedException();
            }

            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository : RepositoryOrigin;
                public sealed partial class CustomerRepository : RepositoryOrigin;
            }
            """
        );

        var diagnostics = ContextHarness
            .Reported(ContextSources.TradingSession, part)
            .Where(diagnostic => diagnostic.Id == "TORP0100")
            .ToList();

        await Assert.That(diagnostics.Count).IsEqualTo(2);

        await Assert
            .That(
                string.Join(
                    ",",
                    diagnostics
                        .Select(diagnostic =>
                            ContextHarness.TextAt(diagnostic, ContextSources.TradingSession, part)
                        )
                        .OrderBy(name => name, StringComparer.Ordinal)
                )
            )
            .IsEqualTo("CustomerRepository,OrderRepository");

        foreach (var diagnostic in diagnostics)
        {
            var repository = ContextHarness.TextAt(diagnostic, ContextSources.TradingSession, part);

            await Assert
                .That(diagnostic.GetMessage(CultureInfo.InvariantCulture))
                .Contains($"TradingSession.{repository}.Session");
        }

        var (_, output) = ContextHarness.Run(ContextSources.TradingSession, part);

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }
}
