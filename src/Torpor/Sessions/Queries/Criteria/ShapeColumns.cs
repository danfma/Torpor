using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The syntax of some columns of a shape, in the order given.</summary>
internal static class ShapeColumns
{
    public static ColumnReference[] Of(EntityShape shape, int[] ordinals)
    {
        var columns = new ColumnReference[ordinals.Length];

        for (var i = 0; i < columns.Length; i++)
        {
            columns[i] = ColumnReference.Named(shape.ColumnAt(ordinals[i]));
        }

        return columns;
    }
}
