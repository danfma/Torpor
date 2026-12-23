using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Counts the distinct rows of some columns, unordered and unpaged.</summary>
internal sealed class DistinctCountShape(EntityShape shape, int[] ordinals) : CriteriaCommandShape
{
    protected override SqlStatement Statement(SqlExpression? where, int parameter) =>
        DistinctCountStatement.Of(
            DistinctSelectStatement.From(shape.Table, ShapeColumns.Of(shape, ordinals), where)
        );

    internal override void Bind(ParameterSink sink) { }
}
