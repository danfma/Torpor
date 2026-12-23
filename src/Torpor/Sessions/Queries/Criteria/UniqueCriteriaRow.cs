using System;
using System.Data.Common;
using Torpor.Conversion;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// The materializer of a projected <c>UniqueResult</c>: at most one row, and, with none, the rule of
/// <see cref="ISQLQuery.UniqueResult{T}"/> (ADR-0041, Decision 1).
/// </summary>
/// <typeparam name="TRow">What the row is read as.</typeparam>
internal struct UniqueCriteriaRow<TRow>(IRowSource<TRow> source) : IMaterializer<TRow?>
{
    private TRow? _row;
    private bool _found;

    public readonly TRow? Result =>
        _found || !ScalarColumn.RejectsNull<TRow>() ? _row : throw Missing();

    public readonly void Begin(DbDataReader reader) { }

    public bool Take(DbDataReader reader)
    {
        if (_found)
        {
            throw new NonUniqueResultException(
                $"UniqueResult() expected at most one {TypeNames.Of<TRow>()}, but the query returned more than one row."
            );
        }

        _found = true;
        _row = source.Read(reader);

        return true;
    }

    private static InvalidOperationException Missing()
    {
        var type = TypeNames.Of<TRow>();

        return new InvalidOperationException(
            $"UniqueResult() found no row, which the non-nullable {type} cannot represent. "
                + "Project the column with OrNull() to get null."
        );
    }
}
