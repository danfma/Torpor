using System.Data.Common;
using Torpor.Conversion;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// The row reader of one execution through <typeparamref name="TProjection"/> (ADR-0006,
/// Decision 7): it holds the execution's column map, taken from the factory's cache of this
/// projection once the statement executed, and hands each row to the projection.
/// </summary>
/// <typeparam name="TResult">The type each row is read as.</typeparam>
/// <typeparam name="TProjection">The projection that reads it.</typeparam>
internal sealed class ProjectionRowReader<TResult, TProjection> : RowReader<TResult>
    where TResult : class
    where TProjection : IProjection<TResult>
{
    private readonly ColumnMapCache<ProjectionColumnMap> _columnMaps;
    private readonly ValueConversions _conversions;
    private readonly string _commandText;

    private ProjectionColumnMap _columns;

    /// <summary>Prepares the rows of one command.</summary>
    /// <param name="columnMaps">The projection's column maps, shared by the factory's sessions.</param>
    /// <param name="conversions">The value conversions of the factory.</param>
    /// <param name="commandText">The command's text, the key of its column map.</param>
    public ProjectionRowReader(
        ColumnMapCache<ProjectionColumnMap> columnMaps,
        ValueConversions conversions,
        string commandText
    )
    {
        _columnMaps = columnMaps;
        _conversions = conversions;
        _commandText = commandText;
    }

    public override void Validate() =>
        TProjection.Validate(_conversions, ProjectionColumnReaders.None);

    public override void Begin(DbDataReader reader) =>
        _columns = _columnMaps.For(_commandText, reader);

    public override TResult Read(DbDataReader reader) =>
        TProjection.Read(reader, _columns, ProjectionColumnReaders.None, _conversions);
}
