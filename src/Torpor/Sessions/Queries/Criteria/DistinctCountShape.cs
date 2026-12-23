using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Counts the distinct values of one column, unordered and unpaged.</summary>
internal sealed class DistinctCountShape(EntityShape shape, int ordinal) : CriteriaCommandShape
{
    protected override SqlStatement Statement(SqlExpression? where, int parameter) =>
        DistinctCountStatement.Of(
            DistinctSelectStatement.From(
                shape.Table,
                [ColumnReference.Named(shape.ColumnAt(ordinal))],
                where
            )
        );

    internal override void Bind(ParameterSink sink) { }
}
