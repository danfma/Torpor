using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>TORP0230: a test that C# passes for a null and SQL does not (ADR-0038, Decision 4).</summary>
public sealed class TextQueryNullSemanticsTests
{
    private const string Parameters =
        "System.Guid c, int p, string s, string[] texts, System.Guid[] ids";

    [Test]
    [Arguments("o.CustomerId != c", "o.CustomerId")]
    [Arguments("c != o.CustomerId", "o.CustomerId")]
    public async Task ATestCSharpPassesForANullWarnsAndStillGenerates(string condition, string path)
    {
        var (diagnostics, source) = Run(condition);

        var warning = diagnostics.Single(diagnostic => diagnostic.Id == "TORP0230");

        await Assert.That(warning.Severity).IsEqualTo(DiagnosticSeverity.Warning);

        await Assert
            .That(TextQueryLocations.MessageOf(warning))
            .IsEqualTo(
                $"Query: '{path}' can be null, and SQL drops its null rows from this test, where C# would keep them; add '|| {path} == null' to keep them, or '&& {path} != null' to say they are not wanted"
            );

        await Assert.That(source).Contains(".Where(");
    }

    /// <summary>A test written under a '!' says the opposite, so the advice names where it goes.</summary>
    [Test]
    [Arguments("!(o.CustomerId == c)", "o.CustomerId")]
    [Arguments("!(o.Notes < s)", "o.Notes")]
    [Arguments("!(o.Notes >= s)", "o.Notes")]
    [Arguments("!texts.Contains(o.Notes)", "o.Notes")]
    [Arguments("!(o.Priority == p && o.Notes == s)", "o.Notes")]
    [Arguments("!!(o.Notes != s)", "o.Notes")]
    // A null test under the '!' that leaves the null rows undecided does not silence it.
    [Arguments("!(o.Notes == s || o.Notes != null)", "o.Notes")]
    [Arguments("!(o.Notes == s && o.Notes == null)", "o.Notes")]
    // Nor does one beside it that drops the rows C# keeps.
    [Arguments("!(o.Notes == s) || o.Notes != null", "o.Notes")]
    public async Task ANegatedTestIsToldToSayWhatItMeansOutsideTheNegation(
        string condition,
        string path
    )
    {
        var (diagnostics, _) = Run(condition);

        var warning = diagnostics.Single(diagnostic => diagnostic.Id == "TORP0230");

        await Assert
            .That(TextQueryLocations.MessageOf(warning))
            .IsEqualTo(
                $"Query: '{path}' can be null, and SQL drops its null rows from this test, where C# would keep them; write the null test outside the '!': '(!(...) || {path} == null)' keeps them, and '(!(...) && {path} != null)' says they are not wanted"
            );
    }

    [Test]
    [Arguments("o.CustomerId == c")]
    [Arguments("o.Notes < s")]
    [Arguments("texts.Contains(o.Notes)")]
    // A '!' over '!=' cancels out.
    [Arguments("!(o.Notes != s)")]
    [Arguments("!!(o.Notes == s)")]
    // A required column holds no null.
    [Arguments("o.Priority != p")]
    [Arguments("!(o.Priority == p)")]
    [Arguments("!ids.Contains(o.Id)")]
    // The same clause says what it wants of the null rows.
    [Arguments("o.CustomerId != c || o.CustomerId == null")]
    [Arguments("o.CustomerId != c && o.CustomerId != null")]
    [Arguments("o.CustomerId == null || o.Priority == p && o.CustomerId != c")]
    [Arguments("!(o.Notes == s) || o.Notes == null")]
    [Arguments("!(o.Notes == s) && o.Notes != null")]
    [Arguments("(!(o.Notes == s) || o.Notes == null) && o.Priority == p")]
    // Under the '!' too, these decide the null rows as C# does.
    [Arguments("!(o.Notes == s || o.Notes == null)")]
    [Arguments("!(o.Notes == s && o.Notes != null)")]
    public async Task ATestThatSaysWhatItMeansDoesNotWarn(string condition)
    {
        var (diagnostics, _) = Run(condition);

        await Assert.That(diagnostics.Where(diagnostic => diagnostic.Id == "TORP0230")).IsEmpty();
    }

    [Test]
    public async Task ANullTestInAnotherWhereClauseDoesNotSilenceTheWarning()
    {
        var (diagnostics, _) = Run("o.CustomerId != c where o.CustomerId != null");

        await Assert
            .That(diagnostics.Count(diagnostic => diagnostic.Id == "TORP0230"))
            .IsEqualTo(1);
    }

    [Test]
    public async Task APragmaSuppressesTheWarning()
    {
        const string members = """
            #pragma warning disable TORP0230
            [Query("from o in Orders where o.CustomerId != c select o")]
            public partial ValueTask<IList<Order>> Find(System.Guid c);
            #pragma warning restore TORP0230
            """;

        var run = ContextHarness.Run(
            ContextSources.TradingSession,
            ContextSources.OrderRepositoryPart(members)
        );

        // The driver delivers a suppressed warning marked as such, and the compiler shows none.
        await Assert
            .That(run.Delivered.Single(found => found.Id == "TORP0230").IsSuppressed)
            .IsTrue();
    }

    /// <summary>The diagnostics and source of a query over one condition; parameters it does not name are left out.</summary>
    private static (System.Collections.Immutable.ImmutableArray<Diagnostic>, string) Run(
        string condition
    )
    {
        var parameters = string.Join(
            ", ",
            Parameters
                .Split(", ")
                .Where(parameter =>
                    System.Text.RegularExpressions.Regex.IsMatch(
                        condition,
                        $@"(?<![.\w]){parameter.Split(' ')[1]}\b"
                    )
                )
        );

        var members =
            $"[Query(\"from o in Orders where {condition} select o\")] public partial ValueTask<IList<Order>> Find({parameters});";

        var (source, output) = ContextHarness.RunOrderRepository(members);
        var errors = ContextHarness.ErrorsOf(output);

        return errors.Length > 0
            ? throw new System.InvalidOperationException($"{errors}\n{source}")
            : (
                TextQueryLocations.Reported(members),
                ContextHarness.ImplementationOf(source, "Find")
            );
    }
}
