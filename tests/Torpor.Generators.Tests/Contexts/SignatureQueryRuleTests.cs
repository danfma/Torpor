using System.Linq;
using System.Threading.Tasks;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>
/// Which partial methods of a repository part are signature queries (ADR-0023, Decision 4): an
/// instance method that states its accessibility and carries no attribute but an inert one. A
/// static method, and a method with any other attribute, is another generator's or a later
/// slice's: it gets no diagnostic and no body from this one.
/// </summary>
public sealed class SignatureQueryRuleTests
{
    private const string Logged = """
        namespace Shop.Persistence;

        [System.AttributeUsage(System.AttributeTargets.Method)]
        public sealed class LoggedAttribute : System.Attribute;
        """;

    /// <summary>An annotation of the kind the JetBrains package declares, in its namespace.</summary>
    private const string Annotations = """
        namespace JetBrains.Annotations;

        [System.AttributeUsage(System.AttributeTargets.Method)]
        public sealed class PureAttribute : System.Attribute;
        """;

    [Test]
    [Arguments(
        """[System.Text.RegularExpressions.GeneratedRegex("a+")] private static partial System.Text.RegularExpressions.Regex Pattern();""",
        "Pattern"
    )]
    [Arguments(
        """[System.Runtime.InteropServices.LibraryImport("c")] internal static partial int getpid();""",
        "getpid"
    )]
    [Arguments("""[Sql("SELECT 1")] public partial ValueTask<long> CountAll();""", "CountAll")]
    [Arguments("public static partial ValueTask<long> CountAll();", "CountAll")]
    [Arguments("public static partial Task<Order> Find<TMarker>(ref string colour);", "Find")]
    public async Task AStaticMethodOrOneWithAnotherAttributeIsNotThisGeneratorsToImplement(
        string declaration,
        string method
    )
    {
        var part = ContextSources.OrderRepositoryPart(declaration);
        var (run, _) = ContextHarness.Run(ContextSources.TradingSession, part, Logged);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert
            .That(ContextHarness.Reported(ContextSources.TradingSession, part, Logged))
            .IsEmpty();

        await Assert.That(generated).Contains("sealed partial class OrderRepository");
        await Assert.That(ContextHarness.ImplementationOf(generated, method)).IsEqualTo("");
    }

    [Test]
    [Arguments("[Obsolete]")]
    [Arguments("""[Obsolete("Count the placed orders instead.")]""")]
    [Arguments(
        "[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]"
    )]
    [Arguments("""[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1024")]""")]
    [Arguments("[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]")]
    [Arguments("[System.Diagnostics.DebuggerStepThrough]")]
    [Arguments(
        "[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]"
    )]
    [Arguments("[JetBrains.Annotations.Pure]")]
    public async Task AnInertAttributeLeavesTheMethodAQuery(string attribute)
    {
        var part = ContextSources.OrderRepositoryPart(
            $"{attribute} public partial ValueTask<long> CountAll();"
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part, Annotations);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert
            .That(ContextHarness.Reported(ContextSources.TradingSession, part, Annotations))
            .IsEmpty();

        await Assert
            .That(ContextHarness.ImplementationOf(generated, "CountAll"))
            .EndsWith("this._session.Query<global::Shop.Order>().CountAsync();");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }

    [Test]
    [Arguments("[Logged]", "Logged")]
    [Arguments("""[System.ComponentModel.Description("every order")]""", "Description")]
    [Arguments("[CLSCompliant(false)]", "CLSCompliant")]
    public async Task AMethodLeftAsideForAnAttributeIsSaidSoOnTheAttributeAsInformation(
        string attribute,
        string named
    )
    {
        var part = ContextSources.OrderRepositoryPart(
            $"{attribute} public partial ValueTask<long> CountAll();"
        );

        var (run, _) = ContextHarness.Run(ContextSources.TradingSession, part, Logged);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        var diagnostic = ContextHarness
            .Reported(ContextSources.TradingSession, part, Logged)
            .Single();

        await Assert.That(diagnostic.Id).IsEqualTo("TORP0097");

        await Assert
            .That(diagnostic.Severity)
            .IsEqualTo(Microsoft.CodeAnalysis.DiagnosticSeverity.Info);

        await Assert
            .That(diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .IsEqualTo(
                $"'CountAll' carries [{named}], so Torpor does not read it as a signature query; another generator must implement it, or the attribute must be removed"
            );

        await Assert
            .That(ContextHarness.TextAt(diagnostic, ContextSources.TradingSession, part, Logged))
            .IsEqualTo(attribute[1..^1]);

        await Assert.That(ContextHarness.ImplementationOf(generated, "CountAll")).IsEqualTo("");
    }

    [Test]
    public async Task AnAttributedMethodOutsideARepositoryIsNotMentioned()
    {
        var source = ContextSources.PersistenceFile(
            """
            [Aggregate(typeof(Order))]
            public sealed partial class Ledger
            {
                [Logged] public partial ValueTask<long> CountAll();

                private sealed partial class Notes
                {
                    [Logged] public partial ValueTask<long> CountAll();
                }
            }
            """
        );

        await Assert.That(ContextHarness.Reported(source, Logged)).IsEmpty();
    }
}
