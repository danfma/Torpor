using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// TORP0230 for one <c>where</c> clause (ADR-0038, Decision 4). SQL drops a null from every
/// comparison, and C# keeps it for <c>!=</c>, and for any other one under a <c>!</c>. A clause
/// that also tests the column for null says what its author wants, and is not warned. Under a
/// <c>!</c> the test must also settle the null rows, since there a test written beside the
/// comparison can say the opposite of what it reads as.
/// </summary>
internal sealed class NullSemantics
{
    private readonly Dictionary<QueryCondition, (string Column, NullRowAnswer Answer)> _tests = [];
    private readonly HashSet<string> _tested = [];

    private readonly List<(string Column, string Path, TextRange Range, bool Negated)> _dropped =
    [];

    public void Tested(ComparisonCondition test, ContextColumn column)
    {
        var passesNull = test.Operator == ComparisonOperator.Equal;

        _tests[test] = (column.Name, NullRowAnswer.Both(passesNull));
        _tested.Add(column.Name);
    }

    /// <summary>
    /// A test of the column against a value, which SQL answers with <c>UNKNOWN</c> for a null.
    /// <paramref name="passesNull"/> is C#'s answer to the test itself, and
    /// <paramref name="negations"/> the number of <c>!</c> it is written under.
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

        if (column.IsNullable && passesNull != (negations % 2 == 1))
        {
            _dropped.Add((column.Name, path, test.Range, negations > 0));
        }
    }

    public IEnumerable<QueryFinding> Findings(QueryCondition clause) =>
        _dropped
            .Where(comparison => !IsAnswered(clause, comparison.Column, comparison.Negated))
            .Select(comparison =>
                QueryFinding.Of(
                    ContextDiagnostics.QueryDropsNullRows,
                    comparison.Range,
                    comparison.Path,
                    AdviceFor(comparison.Path, comparison.Negated)
                )
            );

    private bool IsAnswered(QueryCondition clause, string column, bool negated) =>
        _tested.Contains(column)
        && !(negated && new NullRow(_tests, column).IsDroppedOnlyBySql(clause));

    private static string AdviceFor(string path, bool negated) =>
        negated
            ? $"write the null test outside the '!': '(!(...) || {path} == null)' keeps them, and '(!(...) && {path} != null)' says they are not wanted"
            : $"add '|| {path} == null' to keep them, or '&& {path} != null' to say they are not wanted";
}
