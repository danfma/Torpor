using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// TORP0230 for one <c>where</c> clause (ADR-0038, Decision 4). SQL answers <c>UNKNOWN</c> to a
/// comparison with a null, where C# answers true or false. For each nullable column, the clause
/// is warned when a row holding null in it can be kept by C# and dropped by SQL, once, on a
/// comparison that causes it.
/// </summary>
internal sealed class NullSemantics
{
    private readonly Dictionary<QueryCondition, (string Column, NullRowAnswer Answer)> _tests = [];
    private readonly List<ValueTest> _comparisons = [];

    public void Tested(ComparisonCondition test, ContextColumn column)
    {
        var passesNull = test.Operator == ComparisonOperator.Equal;

        _tests[test] = (column.Name, NullRowAnswer.Both(passesNull));
    }

    /// <summary>
    /// A test of the column against a value, which is never null: criteria refuse a null argument.
    /// <paramref name="passesNull"/> is C#'s answer to the test itself for a null in the column,
    /// and <paramref name="negations"/> the number of <c>!</c> it is written under.
    /// </summary>
    public void Compared(
        QueryCondition test,
        ContextColumn column,
        string path,
        bool passesNull,
        int negations
    )
    {
        _tests[test] = (column.Name, new NullRowAnswer(null, passesNull));

        if (column.IsNullable)
        {
            _comparisons.Add(new ValueTest(test, column.Name, path, negations % 2 == 1));
        }
    }

    public IEnumerable<QueryFinding> Findings(QueryCondition clause) =>
        _comparisons
            .GroupBy(comparison => comparison.Column)
            .Where(column => new NullRow(_tests, column.Key).IsDroppedOnlyBySql(clause))
            .Select(column => CauseAmong(clause, column.ToList()))
            .Select(cause =>
                QueryFinding.Of(
                    ContextDiagnostics.QueryDropsNullRows,
                    cause.Test.Range,
                    cause.Path,
                    AdviceFor(cause)
                )
            );

    /// <summary>
    /// The first comparison that drops the rows with every other one of the column answering as C#
    /// does, among those the advice can change; else the first of them.
    /// </summary>
    private ValueTest CauseAmong(QueryCondition clause, IReadOnlyList<ValueTest> comparisons)
    {
        // Only a comparison whose truth for a null makes C#'s clause truer can lose a row.
        var losing = comparisons
            .Where(comparison => _tests[comparison.Test].Answer.CSharp != comparison.IsNegated)
            .ToList();

        return losing.FirstOrDefault(comparison =>
            new NullRow(AsCSharpButFor(comparison), comparison.Column).IsDroppedOnlyBySql(clause)
        ) ?? losing[0];
    }

    private Dictionary<QueryCondition, (string Column, NullRowAnswer Answer)> AsCSharpButFor(
        ValueTest kept
    ) =>
        _tests.ToDictionary(
            test => test.Key,
            test =>
                test.Key.Equals(kept.Test)
                    ? test.Value
                    : (test.Value.Column, NullRowAnswer.Both(test.Value.Answer.CSharp))
        );

    /// <summary>
    /// The comparison with a null test joined to it answers in SQL as in C#, wherever it stands.
    /// </summary>
    private static string AdviceFor(ValueTest comparison)
    {
        var either = $"'(... || {comparison.Path} == null)'";
        var both = $"'(... && {comparison.Path} != null)'";
        var (keeps, drops) = comparison.IsNegated ? (both, either) : (either, both);

        return $"write this test as {keeps} to keep them, or as {drops} to say they are not wanted";
    }

    private sealed record ValueTest(
        QueryCondition Test,
        string Column,
        string Path,
        bool IsNegated
    );
}
