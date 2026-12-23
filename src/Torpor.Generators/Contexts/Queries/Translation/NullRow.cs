using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// What SQL and C# make of one test for a row that holds null in the column it reads.
/// <see cref="Sql"/> is null for SQL's <c>UNKNOWN</c>.
/// </summary>
internal readonly record struct NullRowAnswer(bool? Sql, bool CSharp)
{
    /// <summary>A null test, which both languages answer alike.</summary>
    public static NullRowAnswer Both(bool answer) => new(answer, answer);
}

/// <summary>
/// Evaluates a clause for a row that holds null in one column, with SQL's three values beside C#'s
/// two. A test that says nothing of the column may be true or false, in both languages alike.
/// </summary>
internal sealed class NullRow(
    IReadOnlyDictionary<QueryCondition, (string Column, NullRowAnswer Answer)> tests,
    string column
)
{
    private static readonly NullRowAnswer[] Unread =
    [
        NullRowAnswer.Both(true),
        NullRowAnswer.Both(false),
    ];

    /// <summary>Whether SQL drops such a row where C# would keep it.</summary>
    public bool IsDroppedOnlyBySql(QueryCondition clause) =>
        AnswersOf(clause).Any(answer => answer.CSharp && answer.Sql != true);

    // Arrays, never a lazy sequence: a join reads its right side once per answer of its left.
    private NullRowAnswer[] AnswersOf(QueryCondition condition) =>
        condition switch
        {
            JunctionCondition junction => junction
                .Terms.Select(AnswersOf)
                .Aggregate((left, right) => Joined(left, right, junction.IsOr)),
            NegationCondition negation => AnswersOf(negation.Term)
                .Select(answer => new NullRowAnswer(!answer.Sql, !answer.CSharp))
                .Distinct()
                .ToArray(),
            _ => tests.TryGetValue(condition, out var test) && test.Column == column
                ? [test.Answer]
                : Unread,
        };

    /// <summary>C#'s <c>&amp;</c> and <c>|</c> over <c>bool?</c> are SQL's <c>AND</c> and <c>OR</c>.</summary>
    private static NullRowAnswer[] Joined(NullRowAnswer[] left, NullRowAnswer[] right, bool isOr) =>
        left.SelectMany(
                _ => right,
                (first, second) =>
                    isOr
                        ? new NullRowAnswer(first.Sql | second.Sql, first.CSharp || second.CSharp)
                        : new NullRowAnswer(first.Sql & second.Sql, first.CSharp && second.CSharp)
            )
            .Distinct()
            .ToArray();
}
