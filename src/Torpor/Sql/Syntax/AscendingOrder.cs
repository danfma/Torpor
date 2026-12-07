using System;

namespace Torpor.Sql.Syntax;

/// <summary>An ascending column sort key.</summary>
public sealed class AscendingOrder : SqlOrder
{
    private AscendingOrder(ColumnReference column) => Column = column;

    /// <summary>Gets the ordered column.</summary>
    public ColumnReference Column { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates an ascending key.</summary>
    public static AscendingOrder Of(ColumnReference column)
    {
        ArgumentNullException.ThrowIfNull(column);
        return new(column);
    }
}
