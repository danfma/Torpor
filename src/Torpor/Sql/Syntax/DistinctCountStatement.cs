using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// The count of the rows of a distinct select: <c>SELECT COUNT(*) FROM (SELECT DISTINCT ...)</c>.
/// NULL counts as one value, as it is one row of the list (ADR-0041, Decision 4).
/// </summary>
public sealed class DistinctCountStatement : SqlStatement
{
    private DistinctCountStatement(DistinctSelectStatement select) => Select = select;

    /// <summary>Gets the distinct select whose rows are counted.</summary>
    public DistinctSelectStatement Select { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates the count of the rows of <paramref name="select"/>.</summary>
    /// <param name="select">The select, with no order and no paging: a count has neither.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="select"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="select"/> is ordered or paged.</exception>
    public static DistinctCountStatement Of(DistinctSelectStatement select)
    {
        ArgumentNullException.ThrowIfNull(select);

        if (!select.OrderBy.IsEmpty || select.Limit is not null || select.Offset is not null)
        {
            throw new ArgumentException(
                "A distinct count has no order and no paging.",
                nameof(select)
            );
        }

        return new(select);
    }
}
