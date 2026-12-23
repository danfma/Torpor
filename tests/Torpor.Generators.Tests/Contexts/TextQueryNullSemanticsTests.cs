using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Contexts;

/// <summary>TORP0230: a test that C# passes for a null and SQL does not (ADR-0038, Decision 4).</summary>
public sealed class TextQueryNullSemanticsTests
{
    private const string Parameters =
        "System.Guid c, System.Guid d, int p, string s, string t, string[] texts, System.Guid[] ids";

    private const string Unless = ")' to say they are not wanted";

    /// <summary>A comparison C# passes for a null: the added test makes SQL pass it too.</summary>
    [Test]
    [Arguments("o.CustomerId != c", "o.CustomerId")]
    [Arguments("c != o.CustomerId", "o.CustomerId")]
    [Arguments("!!(o.Notes != s)", "o.Notes")]
    // A test elsewhere in the clause that leaves the null rows dropped does not silence it.
    [Arguments("o.CustomerId != c || !(o.CustomerId == null)", "o.CustomerId")]
    [Arguments("o.Notes != s && o.Priority == p || o.Notes != null && o.Priority != p", "o.Notes")]
    public async Task ATestCSharpPassesForANullWarnsAndStillGenerates(string condition, string path)
    {
        await AssertWarns(
            condition,
            $"write this test as '(... || {path} == null)' to keep them, or as '(... && {path} != null{Unless}"
        );
    }

    /// <summary>Under an odd number of <c>!</c> the two tests change places, so the advice does too.</summary>
    [Test]
    [Arguments("!(o.CustomerId == c)", "o.CustomerId")]
    [Arguments("!(o.Notes < s)", "o.Notes")]
    [Arguments("!(o.Notes >= s)", "o.Notes")]
    [Arguments("!texts.Contains(o.Notes)", "o.Notes")]
    [Arguments("!(o.Priority == p && o.Notes == s)", "o.Notes")]
    [Arguments("!(o.Priority == p || o.Notes == s)", "o.Notes")]
    [Arguments("!(o.Notes == s || o.Notes != null)", "o.Notes")]
    [Arguments("!(o.Notes == s && o.Notes == null)", "o.Notes")]
    [Arguments("!(o.Notes == s) || o.Notes != null", "o.Notes")]
    public async Task ANegatedTestIsToldTheTestThatKeepsItsNullRows(string condition, string path)
    {
        await AssertWarns(
            condition,
            $"write this test as '(... && {path} != null)' to keep them, or as '(... || {path} == null{Unless}"
        );
    }

    [Test]
    public async Task ManyTestsOfOneColumnInAClauseWarnOnceOnTheOneThatDropsTheRows()
    {
        const string condition = "(o.Notes != s && o.Notes != null) || o.Notes != t";

        var (diagnostics, _) = Run(condition);
        var warning = diagnostics.Single(diagnostic => diagnostic.Id == "TORP0230");
        var members = Members(condition);

        await Assert.That(TextQueryLocations.TextAt(warning, members)).IsEqualTo("o.Notes != t");
    }

    /// <summary>The clause is judged once per node: judging a term again for each answer of the other doubles per level.</summary>
    [Test]
    [Timeout(60_000)]
    public async Task ADeeplyNestedClauseIsJudgedWithoutDoublingPerLevel(
        CancellationToken cancellation
    )
    {
        var condition = "o.Notes != s";

        for (var level = 0; level < 40; level++)
        {
            var junction = level % 2 == 0 ? "&&" : "||";
            condition = $"o.Priority != p {junction} ({condition})";
        }

        var judged = Task.Run(() => Run(condition), cancellation);
        var (diagnostics, _) = await judged.WaitAsync(cancellation);

        await Assert
            .That(diagnostics.Count(diagnostic => diagnostic.Id == "TORP0230"))
            .IsEqualTo(1);
    }

    private static async Task AssertWarns(string condition, string advice)
    {
        var (diagnostics, source) = Run(condition);

        var warning = diagnostics.Single(diagnostic => diagnostic.Id == "TORP0230");
        var path = condition.Contains("o.CustomerId") ? "o.CustomerId" : "o.Notes";

        await Assert.That(warning.Severity).IsEqualTo(DiagnosticSeverity.Warning);

        await Assert
            .That(TextQueryLocations.MessageOf(warning))
            .IsEqualTo(
                $"Query: '{path}' can be null, and SQL drops its null rows from this test, where C# would keep them; {advice}"
            );

        await Assert.That(source).Contains(".Where(");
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
    // Another test of the clause drops the null rows in both languages.
    [Arguments("o.CustomerId != c && o.CustomerId == d")]
    [Arguments("!(o.CustomerId == c) && o.CustomerId == d")]
    // What the message says to write.
    [Arguments("(o.Notes != s || o.Notes == null)")]
    [Arguments("(o.Notes != s && o.Notes != null)")]
    [Arguments("!(o.Priority == p || (o.Notes == s && o.Notes != null))")]
    [Arguments("!(o.Priority == p || (o.Notes == s || o.Notes == null))")]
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
        var members = Members(condition);
        var (source, output) = ContextHarness.RunOrderRepository(members);
        var errors = ContextHarness.ErrorsOf(output);

        return errors.Length > 0
            ? throw new System.InvalidOperationException($"{errors}\n{source}")
            : (
                TextQueryLocations.Reported(members),
                ContextHarness.ImplementationOf(source, "Find")
            );
    }

    private static string Members(string condition)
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

        return $"[Query(\"from o in Orders where {condition} select o\")] public partial ValueTask<IList<Order>> Find({parameters});";
    }
}
