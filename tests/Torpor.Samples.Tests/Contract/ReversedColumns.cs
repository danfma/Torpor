using Torpor.Sql;

namespace Torpor.Samples.Tests.Contract;

/// <summary>
/// A column map for a result that holds the shape's columns in reverse order, so a test can prove
/// generated code reads every column through the map.
/// </summary>
internal readonly struct ReversedColumns(int count) : IColumnMap
{
    public int this[int shapeOrdinal] => count - 1 - shapeOrdinal;
}
