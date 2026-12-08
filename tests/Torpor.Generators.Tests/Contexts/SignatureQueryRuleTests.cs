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

    [Test]
    [Arguments(
        """[System.Text.RegularExpressions.GeneratedRegex("a+")] private static partial System.Text.RegularExpressions.Regex Pattern();""",
        "Pattern"
    )]
    [Arguments(
        """[System.Runtime.InteropServices.LibraryImport("c")] internal static partial int getpid();""",
        "getpid"
    )]
    [Arguments("[Logged] public partial void Changed(string colour);", "Changed")]
    [Arguments("[Logged] public partial ValueTask<long> CountAll();", "CountAll")]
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
    public async Task AnInertAttributeLeavesTheMethodAQuery(string attribute)
    {
        var part = ContextSources.OrderRepositoryPart(
            $"{attribute} public partial ValueTask<long> CountAll();"
        );

        var (run, output) = ContextHarness.Run(ContextSources.TradingSession, part);
        var generated = ContextHarness.ContextSourceOf(run, "TradingSession");

        await Assert.That(ContextHarness.Reported(ContextSources.TradingSession, part)).IsEmpty();

        await Assert
            .That(ContextHarness.ImplementationOf(generated, "CountAll"))
            .EndsWith("Query().CountAsync();");

        await Assert.That(ContextHarness.ErrorsOf(output)).IsEqualTo("");
    }
}
