using System.Collections.Generic;
using System.Data.Common;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The materializer of <see cref="ISQLQuery{TResult}.List"/> for a transformed query (ADR-0006,
/// Decisions 6 and 7): a new instance per row, in order.
/// </summary>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
internal readonly struct ProjectionList<TResult> : IMaterializer<IList<TResult>>
    where TResult : class
{
    private readonly RowReader<TResult> _rows;
    private readonly List<TResult> _results;

    public ProjectionList(RowReader<TResult> rows)
    {
        _rows = rows;
        _results = [];
    }

    public IList<TResult> Result => _results;

    public void Begin(DbDataReader reader) => _rows.Begin(reader);

    public bool Take(DbDataReader reader)
    {
        _results.Add(_rows.Read(reader));

        return true;
    }
}
