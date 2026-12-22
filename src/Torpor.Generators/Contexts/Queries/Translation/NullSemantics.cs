using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// TORP0230 for one <c>where</c> clause (ADR-0038, Decision 4). SQL drops a null from every
/// comparison, and C# keeps it for <c>!=</c>, and for any other one under a <c>!</c>. A clause
/// that also tests the column for null says what its author wants, and is not warned.
/// </summary>
internal sealed class NullSemantics
{
    private readonly HashSet<string> _tested = [];
    private readonly List<(string Column, string Path, TextRange Range)> _dropped = [];

    public void Tested(ContextColumn column) => _tested.Add(column.Name);

    /// <summary>A comparison of the column with a value; <paramref name="trueForNull"/> says C# would pass it for a null.</summary>
    public void Compared(ContextColumn column, string path, TextRange range, bool trueForNull)
    {
        if (column.IsNullable && trueForNull)
        {
            _dropped.Add((column.Name, path, range));
        }
    }

    public IEnumerable<QueryFinding> Findings() =>
        _dropped
            .Where(comparison => !_tested.Contains(comparison.Column))
            .Select(comparison =>
                QueryFinding.Of(
                    ContextDiagnostics.QueryDropsNullRows,
                    comparison.Range,
                    comparison.Path
                )
            );
}
