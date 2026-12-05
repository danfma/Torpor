namespace Torpor.Sql;

/// <summary>
/// The map of a result whose columns are the shape's, in shape order, as in every statement Torpor
/// renders from an <see cref="EntityShape"/>: each shape ordinal is its own reader ordinal. Its only
/// value is <c>default</c>.
/// </summary>
public readonly struct OrderedColumns : IColumnMap
{
    /// <inheritdoc />
    public int this[int shapeOrdinal] => shapeOrdinal;
}
