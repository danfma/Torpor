using System;

namespace Torpor.Sql.Syntax;

/// <summary>A descending column sort key.</summary>
public sealed class DescendingOrder : SqlOrder
{
    private DescendingOrder(ColumnReference column) => Column = column;

    /// <summary>Gets the ordered column.</summary>
    public ColumnReference Column { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a descending key.</summary>
    public static DescendingOrder Of(ColumnReference column)
    {
        ArgumentNullException.ThrowIfNull(column);
        return new(column);
    }
}
