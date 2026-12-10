using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

public sealed class ContextEdgeProbeTests
{
    [Test]
    [Arguments("[Aggregate()]")]
    [Arguments("[Aggregate(typeof())]")]
    [Arguments("[Aggregate(typeof(Missing))]")]
    [Arguments("[Aggregate(typeof(System.Collections.Generic.List<Missing[]>))]")]
    [Arguments(
        "[Aggregate(typeof(System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<Missing>>))]"
    )]
    public async Task HalfTypedAndNestedErrorTypesDoNotProduceExtraDiagnosticsOrBrokenFiles(
        string attribute
    )
    {
        var source = ContextSources.PersistenceFile(
            $$"""
            {{attribute}}
            [Aggregate(typeof(Customer))]
            public sealed partial class ProbeContext;
            """
        );

        var (run, output) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "ProbeContext"))
            .Contains("CustomerRepository");

        await Assert
            .That(
                output
                    .GetDiagnostics()
                    .Where(diagnostic =>
                        diagnostic.Severity >= DiagnosticSeverity.Warning
                        && diagnostic.Location.SourceTree is { } tree
                        && run.GeneratedTrees.Contains(tree)
                    )
            )
            .IsEmpty();
    }

    [Test]
    [Arguments("public partial ValueTask<long> Get(int quantity);", ".Quantity.Eq(@quantity)")]
    [Arguments("public partial ValueTask<long> get();", "get()")]
    [Arguments(
        "public partial ValueTask<System.Collections.Generic.List<Missing>> Incomplete();",
        ""
    )]
    [Arguments("public partial ValueTask<long> Incomplete(Missing value);", "")]
    public async Task OverloadCaseAndHalfTypedMethodsDoNotBreakTheGeneratedFile(
        string member,
        string expected
    )
    {
        var (source, output) = ContextHarness.RunOrderRepository(member);

        await Assert
            .That(source)
            .Contains("this._session.Get<global::Shop.Order, global::System.Guid>(id);");

        await Assert
            .That(
                output
                    .GetDiagnostics()
                    .Where(diagnostic =>
                        diagnostic.Severity >= DiagnosticSeverity.Warning
                        && diagnostic.Location.SourceTree?.FilePath.EndsWith(
                            ".Context.g.cs",
                            System.StringComparison.Ordinal
                        ) == true
                    )
            )
            .IsEmpty();

        if (expected.Length > 0)
        {
            await Assert.That(source).Contains(expected);
        }
    }

    [Test]
    [Arguments("OrderRepository")]
    [Arguments("Missing")]
    [Arguments("System.Collections.Generic.List<Missing>")]
    public async Task AnUnfinishedRepositoryBaseDoesNotThrow(string parent)
    {
        var part = ContextSources.PersistenceFile(
            $$"""
            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository : {{parent}}
                {
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);

        await Assert.That(ContextHarness.Reported(ContextSources.TradingSession, part)).IsEmpty();

        await Assert
            .That(
                output
                    .GetDiagnostics()
                    .Where(diagnostic =>
                        diagnostic.Severity == DiagnosticSeverity.Error
                        && diagnostic.Location.SourceTree is { } tree
                        && run.GeneratedTrees.Contains(tree)
                    )
            )
            .IsEmpty();
    }
}
