using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Reads the current row of a list's select into a result, through its projection.</summary>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
/// <typeparam name="TProjection">The projection that reads it.</typeparam>
internal sealed class ProjectedObjectRowSource<TResult, TProjection>(
    ProjectionColumnMap columns,
    ProjectionColumnReaders readers,
    ValueConversions conversions
) : IRowSource<TResult>
    where TResult : class
    where TProjection : IProjection<TResult>
{
    public TResult Read(DbDataReader reader) =>
        TProjection.Read(reader, columns, readers, conversions);
}
