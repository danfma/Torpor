using System.Collections.Generic;
using System.Data.Common;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The materializer of a projected list: every row, in order.</summary>
/// <typeparam name="TRow">What one row is read as.</typeparam>
internal readonly struct ProjectedRows<TRow>(IRowSource<TRow> source) : IMaterializer<IList<TRow>>
{
    private readonly List<TRow> _rows = [];

    public IList<TRow> Result => _rows;

    public void Begin(DbDataReader reader) { }

    public bool Take(DbDataReader reader)
    {
        _rows.Add(source.Read(reader));

        return true;
    }
}
