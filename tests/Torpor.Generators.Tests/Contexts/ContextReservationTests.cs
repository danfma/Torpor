using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

public sealed class ContextReservationTests
{
    [Test]
    [Arguments("public partial record OrderRepository;", "it is a record")]
    [Arguments("public static partial class OrderRepository;", "it is static")]
    [Arguments("public abstract partial class OrderRepository;", "it is abstract")]
    [Arguments(
        "public partial class OrderRepository(int dependency);",
        "it declares a primary constructor"
    )]
    [Arguments("public class OrderRepository;", "it is not partial")]
    public async Task AnUnsupportedRepositoryShapeIsRefusedWithoutBrokenGeneratedCode(
        string declaration,
        string reason
    )
    {
        var part = ContextSources.PersistenceFile(
            $$"""
            public sealed partial class TradingSession
            {
                {{declaration}}
            }
            """
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);
        var diagnostics = ContextHarness.Reported(ContextSources.TradingSession, part);

        await Assert
            .That(string.Join(",", diagnostics.Select(diagnostic => diagnostic.Id)))
            .IsEqualTo("TORP0099");

        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0099");
        await Assert.That(diagnostic.GetMessage(CultureInfo.InvariantCulture)).Contains(reason);

        await Assert
            .That(ContextHarness.TextAt(diagnostic, ContextSources.TradingSession, part))
            .IsEqualTo("OrderRepository");

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "TradingSession"))
            .DoesNotContain("class OrderRepository");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("Query")]
    [Arguments("Get")]
    [Arguments("GetAsync")]
    [Arguments("Add")]
    [Arguments("Delete")]
    [Arguments("_session")]
    [Arguments("_orders")]
    public async Task ARepositoryNameWrittenByTheGeneratorIsRefused(string name)
    {
        var source = ContextSources.TradingSession.Replace(
            "[Aggregate(typeof(Order))]",
            $"[Aggregate(typeof(Order), Repository = \"{name}\")]",
            StringComparison.Ordinal
        );

        var (run, output) = ContextHarness.Run(source);
        var diagnostics = ContextHarness.Reported(source);

        await Assert
            .That(string.Join(",", diagnostics.Select(diagnostic => diagnostic.Id)))
            .IsEqualTo("TORP0096");

        var diagnostic = diagnostics.Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0096");
        await Assert.That(diagnostic.GetMessage(CultureInfo.InvariantCulture)).Contains(name);

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "TradingSession"))
            .DoesNotContain($"class {name}");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task AnAggregateFieldThatIsAKeywordIsEscapedEverywhere()
    {
        var source = ContextSources.TradingSession.Replace(
            "[Aggregate(typeof(Order))]",
            "[Aggregate(typeof(Order), Property = \"_arglist\")]",
            StringComparison.Ordinal
        );

        var (run, output) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();

        await Assert
            .That(ContextHarness.ContextSourceOf(run, "TradingSession"))
            .Contains("@__arglist");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    public async Task ANestedTypeAndInheritedMembersReserveTheSessionFieldAndForwarders()
    {
        var part = ContextSources.PersistenceFile(
            """
            public class RepositoryOrigin
            {
                protected class _session2;
                public ISession Session => throw new NotSupportedException();
                public Order? Get(Guid id) => null;
                public int Query() => 1;
            }

            public sealed partial class TradingSession
            {
                public sealed partial class OrderRepository : RepositoryOrigin
                {
                    private class _session;
                    public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert.That(ContextHarness.Reported(ContextSources.TradingSession, part)).IsEmpty();
        await Assert.That(generated).Contains("ISession _session3;");
        await Assert.That(generated).DoesNotContain("ISession Session => this._session3;");

        await Assert
            .That(generated)
            .DoesNotContain("public global::Shop.Order? Get(global::System.Guid id) =>");

        await Assert.That(generated).DoesNotContain("ICriteria<global::Shop.Order> Query()");

        await Assert
            .That(ContextHarness.ImplementationOf(generated, "CountAll"))
            .Contains("this._session3.Query<");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("public ISession Session => throw new NotSupportedException();")]
    [Arguments("public int Query() => 1;")]
    [Arguments("public Order? Get(Guid id) => null;")]
    [Arguments("public class Query;")]
    [Arguments("public int Get => 1;")]
    public async Task AHandWrittenMemberStandsInPlaceOfItsForwarder(string member)
    {
        var (source, output) = ContextHarness.RunOrderRepository(
            member + "\npublic partial ValueTask<long> CountAll();"
        );

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");

        await Assert
            .That(ContextHarness.ImplementationOf(source, "CountAll"))
            .Contains("this._session.Query<");

        await Assert.That(source).Contains("this._session.GetAsync<");
    }

    [Test]
    public async Task AnErrorInsideAnAggregateTypeIsLeftToTheCompiler()
    {
        var source = ContextSources.TradingSession.Replace(
            "[Aggregate(typeof(Order))]",
            "[Aggregate(typeof(System.Collections.Generic.List<Missing>))]",
            StringComparison.Ordinal
        );

        var (run, output) = ContextHarness.Run(source);

        await Assert.That(ContextHarness.Reported(source)).IsEmpty();
        await Assert.That(ContextHarness.ErrorsOf(output)).Contains("CS0246");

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
