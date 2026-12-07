using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Builds an unpaged, unordered COUNT(*) with no trailing parameters.</summary>
internal sealed class CountShape(EntityShape shape) : CriteriaCommandShape
{
    protected override SqlStatement Statement(SqlExpression? where, int parameter) =>
        CountStatement.From(shape.Table, where);

    internal override void Bind(ParameterSink sink) { }
}
