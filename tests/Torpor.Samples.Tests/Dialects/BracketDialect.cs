using System;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Samples.Tests.Dialects;

/// <summary>
/// A dialect declared outside Torpor, in an assembly without <c>InternalsVisibleTo</c>: it quotes
/// with brackets and writes keywords in lower case, so its output cannot be PostgreSQL's by accident.
/// Like any dialect, it owns its operator precedence: a compound operand of <c>=</c> is
/// parenthesized, and the conjunction is parenthesized as a whole.
/// </summary>
internal sealed class BracketDialect : ISqlDialect
{
    public void Write(CreateEnumTypeStatement statement, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(statement, writer);

    public void Write(AddEnumCheckConstraintStatement statement, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(statement, writer);

    public void Write(TextEnumCheck check, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(check, writer);

    public void Write(NumericEnumCheck check, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(check, writer);

    public void Write(FlagsEnumCheck check, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(check, writer);

    public void Write(Inequality expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(LessThan expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(LessThanOrEqual expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(GreaterThan expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(GreaterThanOrEqual expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(FunctionCall expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(Like expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(IsNull expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(IsNotNull expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(Negation expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(FalsePredicate expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(Disjunction expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(InPredicate expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(InArrayPredicate expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(InKeysPredicate expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(AscendingOrder expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(DescendingOrder expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(CountStatement expression, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(expression, writer);

    public void Write(DistinctSelectStatement statement, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(statement, writer);

    public void Write(DistinctCountStatement statement, SqlTextWriter writer) =>
        Torpor.Sql.Dialects.PostgreSqlDialect.Instance.Write(statement, writer);

    public void Write(LockingSelectStatement statement, SqlTextWriter writer)
    {
        statement.Select.Accept(writer);
        writer.Write(' ');
        statement.RowLock.Accept(writer);
    }

    public void Write(UpdateLock rowLock, SqlTextWriter writer) => writer.Write("for update");

    public void Write(UpdateLockNoWait rowLock, SqlTextWriter writer) =>
        writer.Write("for update nowait");

    /// <summary>
    /// This dialect's database has no lock that spares the key, so it writes the next stronger lock
    /// it has, its exclusive one: never a weaker lock than the node asks, and never none.
    /// </summary>
    public void Write(NoKeyUpdateLock rowLock, SqlTextWriter writer) => writer.Write("for update");

    public string QuoteIdentifier(string identifier) =>
        $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";

    public void Write(SelectStatement statement, SqlTextWriter writer)
    {
        writer.Write("select ");
        WriteList(statement.Columns, writer);
        writer.Write(" from ");
        WriteTable(statement.Table, writer);

        if (statement.Where is { } where)
        {
            writer.Write(" where ");
            where.Accept(writer);
        }
    }

    public void Write(InsertStatement statement, SqlTextWriter writer)
    {
        writer.Write("insert into ");
        WriteTable(statement.Table, writer);
        writer.Write('(');
        WriteList(statement.Columns, writer);
        writer.Write(") values (");
        WriteList(statement.Values, writer);
        writer.Write(')');
    }

    public void Write(UpdateStatement statement, SqlTextWriter writer)
    {
        var assignments = statement.Assignments;

        writer.Write("update ");
        WriteTable(statement.Table, writer);
        writer.Write(" set ");

        for (var i = 0; i < assignments.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(',');
            }

            assignments[i].Column.Accept(writer);
            writer.Write('=');
            assignments[i].Value.Accept(writer);
        }

        writer.Write(" where ");
        statement.Where.Accept(writer);
    }

    public void Write(DeleteStatement statement, SqlTextWriter writer)
    {
        writer.Write("delete from ");
        WriteTable(statement.Table, writer);
        writer.Write(" where ");
        statement.Where.Accept(writer);
    }

    public void Write(JoinSelectStatement statement, SqlTextWriter writer)
    {
        writer.Write("select ");
        WriteList(statement.Columns, writer);
        writer.Write(" from ");
        statement.Table.Accept(writer);

        var joins = statement.Joins;

        for (var i = 0; i < joins.Length; i++)
        {
            writer.Write(' ');
            joins[i].Accept(writer);
        }

        if (statement.Where is { } where)
        {
            writer.Write(" where ");
            where.Accept(writer);
        }
    }

    public void Write(TableAlias tableAlias, SqlTextWriter writer)
    {
        WriteTable(tableAlias.Table, writer);
        writer.Write(" as ");
        writer.WriteIdentifier(tableAlias.Alias);
    }

    public void Write(InnerJoinClause clause, SqlTextWriter writer)
    {
        writer.Write("inner join ");
        clause.Table.Accept(writer);
        writer.Write(" on ");
        clause.On.Accept(writer);
    }

    public void Write(AliasedColumn expression, SqlTextWriter writer)
    {
        expression.Expression.Accept(writer);
        writer.Write(" as ");
        writer.WriteIdentifier(expression.Alias);
    }

    public void Write(QualifiedColumnReference expression, SqlTextWriter writer)
    {
        writer.WriteIdentifier(expression.Alias);
        writer.Write('.');
        writer.WriteIdentifier(expression.Name);
    }

    public void Write(ColumnReference expression, SqlTextWriter writer) =>
        writer.WriteIdentifier(expression.Name);

    public void Write(ParameterReference expression, SqlTextWriter writer) =>
        writer.WriteParameter(expression.Index);

    public void Write(Equality expression, SqlTextWriter writer)
    {
        WriteOperand(expression.Left, writer);
        writer.Write('=');
        WriteOperand(expression.Right, writer);
    }

    public void Write(Conjunction expression, SqlTextWriter writer)
    {
        var terms = expression.Terms;

        writer.Write('(');

        for (var i = 0; i < terms.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(" and ");
            }

            terms[i].Accept(writer);
        }

        writer.Write(')');
    }

    /// <summary>The table, its schema first when it has one, each part quoted on its own.</summary>
    private static void WriteTable(TableName table, SqlTextWriter writer)
    {
        if (table.Schema is { } schema)
        {
            writer.WriteIdentifier(schema);
            writer.Write('.');
        }

        writer.WriteIdentifier(table.Name);
    }

    /// <summary>A column or a parameter as is; any other operand of <c>=</c> in parentheses.</summary>
    private static void WriteOperand(SqlExpression operand, SqlTextWriter writer)
    {
        if (operand is ColumnReference or QualifiedColumnReference or ParameterReference)
        {
            operand.Accept(writer);

            return;
        }

        writer.Write('(');
        operand.Accept(writer);
        writer.Write(')');
    }

    private static void WriteList<TExpression>(
        ReadOnlySpan<TExpression> expressions,
        SqlTextWriter writer
    )
        where TExpression : SqlExpression
    {
        for (var i = 0; i < expressions.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(',');
            }

            expressions[i].Accept(writer);
        }
    }
}
