using Torpor.Sql;

namespace Torpor.Samples.Tests.CompositeKeys;

internal readonly struct ReversedColumns : IColumnMap
{
    public int this[int ordinal] => 3 - ordinal;
}
