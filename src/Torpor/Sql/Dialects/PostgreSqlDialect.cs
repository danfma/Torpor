using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Dialects;

/// <summary>
/// The PostgreSQL dialect. It always quotes identifiers, which is safe because column names follow
/// the snake_case schema contract and quoting can never change their meaning.
/// </summary>
public sealed partial class PostgreSqlDialect
    : ISqlDialect,
        IColumnArrayUpdateDialect,
        IJsonSqlDialect
{
    private const string UnnestTargetAlias = "t";
    private const string UnnestValuesAlias = "v";
    private const string UnnestOrdinalAlias = "ord";

    private PostgreSqlDialect() { }

    /// <summary>Gets the shared, stateless instance; the only one.</summary>
    public static PostgreSqlDialect Instance { get; } = new();

    /// <inheritdoc />
    /// <remarks>
    /// PostgreSQL identifiers cannot contain NUL, and a NUL would truncate the statement in drivers
    /// that pass it as a C string, so it is rejected instead of escaped.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// <paramref name="identifier"/> is null, empty, whitespace, or contains the NUL character.
    /// </exception>
    public string QuoteIdentifier(string identifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(identifier);

        if (identifier.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "A PostgreSQL identifier cannot contain the NUL character.",
                nameof(identifier)
            );
        }

        var escaped = identifier.Contains('"', StringComparison.Ordinal)
            ? identifier.Replace("\"", "\"\"", StringComparison.Ordinal)
            : identifier;

        return string.Concat("\"", escaped, "\"");
    }

    /// <inheritdoc />
    public void Write(SelectStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("SELECT ");

        WriteSelection(
            new(
                statement.Table,
                statement.Columns,
                statement.Where,
                statement.OrderBy,
                statement.Limit,
                statement.Offset
            ),
            writer
        );
    }

    /// <inheritdoc />
    public void Write(DistinctSelectStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("SELECT DISTINCT ");

        WriteSelection(
            new(
                statement.Table,
                statement.Columns,
                statement.Where,
                statement.OrderBy,
                statement.Limit,
                statement.Offset
            ),
            writer
        );
    }

    /// <inheritdoc />
    public void Write(DistinctCountStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("SELECT COUNT(*) FROM (");
        statement.Select.Accept(writer);
        writer.Write(") AS d");
    }

    /// <inheritdoc />
    public void Write(InsertStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("INSERT INTO ");
        WriteTable(statement.Table, writer);
        writer.Write(" (");
        WriteList(statement.Columns, writer);
        writer.Write(") VALUES (");
        WriteList(statement.Values, writer);
        writer.Write(')');
        WriteReturning(statement.Returning, writer);
    }

    /// <inheritdoc />
    public void Write(UpdateStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        var assignments = statement.Assignments;

        writer.Write("UPDATE ");
        WriteTable(statement.Table, writer);
        writer.Write(" SET ");

        for (var i = 0; i < assignments.Length; i++)
        {
            WriteSeparator(i, writer);
            assignments[i].Column.Accept(writer);
            writer.Write(" = ");
            assignments[i].Value.Accept(writer);
        }

        WriteWhere(statement.Where, writer);
        WriteReturning(statement.Returning, writer);
    }

    /// <inheritdoc />
    public void Write(DeleteStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("DELETE FROM ");
        WriteTable(statement.Table, writer);
        WriteWhere(statement.Where, writer);
    }

    /// <inheritdoc />
    public void Write(JoinSelectStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("SELECT ");
        WriteList(statement.Columns, writer);
        writer.Write(" FROM ");
        statement.Table.Accept(writer);

        var joins = statement.Joins;

        for (var i = 0; i < joins.Length; i++)
        {
            writer.Write(' ');
            joins[i].Accept(writer);
        }

        if (statement.Where is { } where)
        {
            WriteWhere(where, writer);
        }
    }

    /// <inheritdoc />
    public void Write(TableAlias tableAlias, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(tableAlias);
        ArgumentNullException.ThrowIfNull(writer);

        WriteTable(tableAlias.Table, writer);
        writer.Write(" AS ");
        writer.WriteIdentifier(tableAlias.Alias);
    }

    /// <inheritdoc />
    public void Write(InnerJoinClause clause, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(clause);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("INNER JOIN ");
        clause.Table.Accept(writer);
        writer.Write(" ON ");
        clause.On.Accept(writer);
    }

    /// <inheritdoc />
    public void Write(AliasedColumn expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        expression.Expression.Accept(writer);
        writer.Write(" AS ");
        writer.WriteIdentifier(expression.Alias);
    }

    /// <inheritdoc />
    public void Write(QualifiedColumnReference expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        WriteQualifiedColumn(expression.Alias, expression.Name, writer);
    }

    /// <inheritdoc />
    public void Write(ColumnReference expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteIdentifier(expression.Name);
    }

    /// <inheritdoc />
    public void Write(ParameterReference expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        writer.WriteParameter(expression.Index);
    }

    /// <inheritdoc />
    public void Write(Equality expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        WriteOperand(expression.Left, writer);
        writer.Write(" = ");
        WriteOperand(expression.Right, writer);
    }

    /// <inheritdoc />
    /// <remarks>
    /// The terms are written without parentheses: every expression node binds at least as tightly
    /// as <c>AND</c> (<c>=</c> binds tighter, and a nested conjunction is associative). A node that
    /// binds looser, such as a future <c>OR</c>, must be parenthesized here.
    /// </remarks>
    public void Write(Conjunction expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        var terms = expression.Terms;

        for (var i = 0; i < terms.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(" AND ");
            }

            if (terms[i] is Disjunction)
            {
                writer.Write('(');
                terms[i].Accept(writer);
                writer.Write(')');
            }
            else
            {
                terms[i].Accept(writer);
            }
        }
    }

    /// <inheritdoc />
    public void Write(Inequality expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        WriteComparison(expression.Left, expression.Right, " <> ", writer);
    }

    /// <inheritdoc />
    public void Write(LessThan expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        WriteComparison(expression.Left, expression.Right, " < ", writer);
    }

    /// <inheritdoc />
    public void Write(LessThanOrEqual expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        WriteComparison(expression.Left, expression.Right, " <= ", writer);
    }

    /// <inheritdoc />
    public void Write(GreaterThan expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        WriteComparison(expression.Left, expression.Right, " > ", writer);
    }

    /// <inheritdoc />
    public void Write(GreaterThanOrEqual expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        WriteComparison(expression.Left, expression.Right, " >= ", writer);
    }

    /// <inheritdoc />
    public void Write(FunctionCall expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        PostgreSqlFunctions.Write(expression, writer);
    }

    /// <inheritdoc />
    public void Write(Like expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        WriteComparison(expression.Left, expression.Right, " LIKE ", writer);
    }

    /// <inheritdoc />
    public void Write(IsNull expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);
        WriteOperand(expression.Operand, writer);
        writer.Write(" IS NULL");
    }

    /// <inheritdoc />
    public void Write(IsNotNull expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);
        WriteOperand(expression.Operand, writer);
        writer.Write(" IS NOT NULL");
    }

    /// <inheritdoc />
    public void Write(Negation expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write("NOT (");
        expression.Operand.Accept(writer);
        writer.Write(')');
    }

    /// <inheritdoc />
    public void Write(FalsePredicate expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write("FALSE");
    }

    /// <inheritdoc />
    public void Write(Disjunction expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);
        var terms = expression.Terms;

        for (var i = 0; i < terms.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(" OR ");
            }

            terms[i].Accept(writer);
        }
    }

    /// <inheritdoc />
    public void Write(InPredicate expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);
        WriteOperand(expression.Operand, writer);
        writer.Write(" IN (");
        WriteList(expression.Values, writer);
        writer.Write(')');
    }

    /// <inheritdoc />
    public void Write(InArrayPredicate expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);
        WriteOperand(expression.Operand, writer);
        writer.Write(" = ANY(");
        expression.Values.Accept(writer);
        writer.Write(')');
    }

    /// <inheritdoc />
    public void Write(InKeysPredicate expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        var operands = expression.Operands;

        writer.Write('(');

        for (var i = 0; i < operands.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(", ");
            }

            WriteOperand(operands[i], writer);
        }

        var valueTypes = expression.ValueTypes;
        var values = expression.Values;

        writer.Write(") IN (");

        if (valueTypes.IsEmpty)
        {
            writer.Write("SELECT *");
            WriteUnnestArguments(values, writer);
        }
        else
        {
            WriteCastUnnest(valueTypes, values, writer);
        }

        writer.Write(')');
    }

    /// <inheritdoc />
    public void Write(AscendingOrder order, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(writer);
        order.Column.Accept(writer);
        writer.Write(" ASC");
    }

    /// <inheritdoc />
    public void Write(DescendingOrder order, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(writer);
        order.Column.Accept(writer);
        writer.Write(" DESC");
    }

    /// <inheritdoc />
    public void Write(CountStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write("SELECT COUNT(*) FROM ");
        WriteTable(statement.Table, writer);

        if (statement.Where is { } where)
        {
            WriteWhere(where, writer);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// The lock follows the whole select, <c>LIMIT</c> and <c>OFFSET</c> included: PostgreSQL locks
    /// the rows the statement returns. There is no <c>OF</c>: the select reads one table.
    /// </remarks>
    public void Write(LockingSelectStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        statement.Select.Accept(writer);
        writer.Write(' ');
        statement.RowLock.Accept(writer);
    }

    /// <inheritdoc />
    public void Write(UpdateLock rowLock, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(rowLock);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("FOR UPDATE");
    }

    /// <inheritdoc />
    public void Write(UpdateLockNoWait rowLock, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(rowLock);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("FOR UPDATE NOWAIT");
    }

    /// <inheritdoc />
    public void Write(NoKeyUpdateLock rowLock, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(rowLock);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("FOR NO KEY UPDATE");
    }

    /// <inheritdoc />
    public void Write(CreateEnumTypeStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write("CREATE TYPE ");
        WriteDatabaseType(statement.Type, writer);
        writer.Write(" AS ENUM (");
        WriteLiterals(statement.Labels, writer);
        writer.Write(')');
    }

    /// <inheritdoc />
    public void Write(AddEnumCheckConstraintStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);
        writer.Write("ALTER TABLE ");
        WriteTable(statement.Table, writer);
        writer.Write(" ADD CONSTRAINT ");
        writer.WriteIdentifier(statement.ConstraintName);
        writer.Write(" CHECK (");
        statement.Check.Accept(writer);
        writer.Write(')');
    }

    /// <inheritdoc />
    public void Write(TextEnumCheck check, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteIdentifier(check.Column);
        writer.Write(" IN (");
        WriteLiterals(check.Labels, writer);
        writer.Write(')');
    }

    /// <inheritdoc />
    public void Write(NumericEnumCheck check, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteIdentifier(check.Column);
        writer.Write(" IN (");
        writer.Write(
            string.Join(
                ", ",
                check.Values.Select(value => value.ToString(CultureInfo.InvariantCulture))
            )
        );
        writer.Write(')');
    }

    /// <inheritdoc />
    /// <remarks>
    /// A negative mask is parenthesized, so <c>~</c> binds to the whole number: <c>~(-8)</c>.
    /// </remarks>
    public void Write(FlagsEnumCheck check, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(check);
        ArgumentNullException.ThrowIfNull(writer);

        var mask = check.Mask.ToString(CultureInfo.InvariantCulture);

        writer.Write('(');
        writer.WriteIdentifier(check.Column);
        writer.Write(" & ~");
        writer.Write(check.Mask < 0 ? $"({mask})" : mask);
        writer.Write(") = 0");
    }

    /// <inheritdoc />
    public void Write(ColumnArrayUpdateStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("UPDATE ");
        WriteTable(statement.Table, writer);
        writer.Write(" AS ");
        writer.WriteIdentifier(UnnestTargetAlias);

        var assignedCount = WriteSetClause(statement, writer);

        var sliceCount =
            assignedCount + statement.Keys.Length + (statement.VersionColumn is not null ? 1 : 0);

        WriteUnnestFromClause(sliceCount, writer);
        WriteWhereClause(statement, assignedCount, writer);
        WriteReturningClause(statement, writer);
    }

    /// <inheritdoc />
    public void Write(JsonPathExtract expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        var scalarType = expression.ScalarType;

        if (scalarType is not null)
        {
            writer.Write('(');
        }

        expression.Column.Accept(writer);

        var path = expression.Path;

        for (var i = 0; i < path.Length; i++)
        {
            var isFinalTextStep = expression.AsText && i == path.Length - 1;

            writer.Write(isFinalTextStep ? "->>" : "->");
            WriteLiteral(path[i], writer);
        }

        if (scalarType is { } cast)
        {
            writer.Write(")::");
            writer.Write(CastKeyword(cast));
        }
    }

    /// <inheritdoc />
    public void Write(JsonContains expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        WriteOperand(expression.Target, writer);
        writer.Write(" @> ");
        expression.Probe.Accept(writer);
    }

    /// <inheritdoc />
    public void Write(JsonHasKey expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        WriteOperand(expression.Target, writer);
        writer.Write(" ? ");
        expression.Key.Accept(writer);
    }

    /// <inheritdoc />
    public void Write(JsonHasAnyKey expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        WriteOperand(expression.Target, writer);
        writer.Write(" ?| ");
        WriteTextArray(expression.Keys, writer);
    }

    /// <inheritdoc />
    public void Write(JsonHasAllKeys expression, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        WriteOperand(expression.Target, writer);
        writer.Write(" ?& ");
        WriteTextArray(expression.Keys, writer);
    }

    /// <inheritdoc />
    public void Write(AscendingJsonOrder order, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(writer);

        WriteOperand(order.Expression, writer);
        writer.Write(" ASC");
    }

    /// <inheritdoc />
    public void Write(DescendingJsonOrder order, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(writer);

        WriteOperand(order.Expression, writer);
        writer.Write(" DESC");
    }

    private static void WriteLiteral(string value, SqlTextWriter writer)
    {
        if (value.Contains('\\', StringComparison.Ordinal))
        {
            writer.Write("E'");
            writer.Write(
                value
                    .Replace("\\", "\\\\", StringComparison.Ordinal)
                    .Replace("'", "''", StringComparison.Ordinal)
            );
            writer.Write('\'');

            return;
        }

        writer.Write('\'');

        if (value.Contains('\'', StringComparison.Ordinal))
        {
            writer.Write(value.Replace("'", "''", StringComparison.Ordinal));
        }
        else
        {
            writer.Write(value);
        }

        writer.Write('\'');
    }

    private static void WriteTextArray(ReadOnlySpan<ParameterReference> keys, SqlTextWriter writer)
    {
        writer.Write("ARRAY[");

        for (var i = 0; i < keys.Length; i++)
        {
            WriteSeparator(i, writer);
            keys[i].Accept(writer);
        }

        writer.Write("]::text[]");
    }

    private static string CastKeyword(JsonScalarType scalarType) =>
        scalarType switch
        {
            JsonScalarType.Int16 => "smallint",
            JsonScalarType.Int32 => "integer",
            JsonScalarType.Int64 => "bigint",
            JsonScalarType.Decimal => "numeric",
            JsonScalarType.Float32 => "real",
            JsonScalarType.Float64 => "double precision",
            JsonScalarType.Boolean => "boolean",
            JsonScalarType.Guid => "uuid",
            JsonScalarType.DateTimeOffset => "timestamptz",
            JsonScalarType.DateTime => "timestamptz",
            JsonScalarType.DateOnly => "date",
            JsonScalarType.TimeOnly => "time",
            _ => throw new ArgumentOutOfRangeException(
                nameof(scalarType),
                scalarType,
                "The JSON scalar type is not supported."
            ),
        };

    /// <summary>Single-quoted text literals, each with its quotes doubled.</summary>
    private static void WriteLiterals(IEnumerable<string> labels, SqlTextWriter writer) =>
        writer.Write(
            string.Join(
                ", ",
                labels.Select(label => $"'{label.Replace("'", "''", StringComparison.Ordinal)}'")
            )
        );

    private static void WriteComparison(
        SqlExpression left,
        SqlExpression right,
        string operation,
        SqlTextWriter writer
    )
    {
        ArgumentNullException.ThrowIfNull(writer);
        WriteOperand(left, writer);
        writer.Write(operation);
        WriteOperand(right, writer);
    }

    /// <summary>
    /// Writes an operand of <c>=</c>. A column or a parameter is written as is; any other operand is
    /// parenthesized, because <c>=</c> is non-associative (<c>a = b = c</c> is a syntax error) and
    /// binds tighter than <c>AND</c>. A node added later is parenthesized by default, which is safe.
    /// </summary>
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

    private static int WriteSetClause(ColumnArrayUpdateStatement statement, SqlTextWriter writer)
    {
        writer.Write(" SET ");

        var assignments = statement.Assignments;
        var parameter = 0;

        for (var i = 0; i < assignments.Length; i++)
        {
            WriteSeparator(i, writer);
            writer.WriteIdentifier(assignments[i].Column.Name);
            writer.Write(" = ");
            WriteCastSliceReference(parameter, assignments[i].DatabaseType, writer);
            parameter++;
        }

        if (statement.NextVersionColumn is { } nextVersion)
        {
            WriteSeparator(parameter, writer);
            writer.WriteIdentifier(nextVersion.Name);
            writer.Write(" = ");
            WriteQualifiedColumn(UnnestValuesAlias, SliceAlias(parameter), writer);
            parameter++;
        }
        else if (assignments.IsEmpty && statement.TouchedKeyColumn is { } touchedKey)
        {
            writer.WriteIdentifier(touchedKey.Name);
            writer.Write(" = ");
            WriteQualifiedColumn(UnnestTargetAlias, touchedKey.Name, writer);
        }

        return parameter;
    }

    private static void WriteUnnestFromClause(int sliceCount, SqlTextWriter writer)
    {
        writer.Write(" FROM ");
        WriteUnnestSource(sliceCount, ordinality: true, writer);
    }

    /// <summary>Writes <c>unnest($1, ...) [WITH ORDINALITY] AS "v"("c0", ...[, "ord"])</c>.</summary>
    private static void WriteUnnestSource(int sliceCount, bool ordinality, SqlTextWriter writer)
    {
        writer.Write("unnest(");

        for (var i = 0; i < sliceCount; i++)
        {
            WriteSeparator(i, writer);
            ParameterReference.At(i).Accept(writer);
        }

        writer.Write(ordinality ? ") WITH ORDINALITY AS " : ") AS ");
        writer.WriteIdentifier(UnnestValuesAlias);
        writer.Write('(');

        for (var i = 0; i < sliceCount; i++)
        {
            WriteSeparator(i, writer);
            writer.WriteIdentifier(SliceAlias(i));
        }

        if (ordinality)
        {
            writer.Write(", ");
            writer.WriteIdentifier(UnnestOrdinalAlias);
        }

        writer.Write(')');
    }

    private static void WriteWhereClause(
        ColumnArrayUpdateStatement statement,
        int parameter,
        SqlTextWriter writer
    )
    {
        writer.Write(" WHERE ");

        var keys = statement.Keys;

        for (var i = 0; i < keys.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(" AND ");
            }

            WriteQualifiedColumn(UnnestTargetAlias, keys[i].Column.Name, writer);
            writer.Write(" = ");
            WriteCastSliceReference(parameter, keys[i].DatabaseType, writer);
            parameter++;
        }

        if (statement.VersionColumn is { } version)
        {
            writer.Write(" AND ");
            WriteQualifiedColumn(UnnestTargetAlias, version.Name, writer);
            writer.Write(" = ");
            WriteQualifiedColumn(UnnestValuesAlias, SliceAlias(parameter), writer);
            parameter++;
        }

        if (statement.TenantColumn is { } tenant)
        {
            writer.Write(" AND ");
            WriteQualifiedColumn(UnnestTargetAlias, tenant.Name, writer);
            writer.Write(" = ");
            ParameterReference.At(parameter).Accept(writer);
        }
    }

    private static void WriteReturningClause(
        ColumnArrayUpdateStatement statement,
        SqlTextWriter writer
    )
    {
        writer.Write(" RETURNING ");
        WriteQualifiedColumn(UnnestValuesAlias, UnnestOrdinalAlias, writer);

        if (statement.ReturnsVersion)
        {
            writer.Write(", ");
            WriteQualifiedColumn(UnnestTargetAlias, statement.VersionColumn!.Name, writer);
        }
    }

    private static void WriteCastSliceReference(
        int parameter,
        DatabaseTypeName? databaseType,
        SqlTextWriter writer
    )
    {
        WriteQualifiedColumn(UnnestValuesAlias, SliceAlias(parameter), writer);

        if (databaseType is { } castType)
        {
            writer.Write("::");
            WriteDatabaseType(castType, writer);
        }
    }

    private static void WriteCastUnnest(
        ReadOnlySpan<DatabaseTypeName?> valueTypes,
        ReadOnlySpan<ParameterReference> values,
        SqlTextWriter writer
    )
    {
        writer.Write("SELECT ");

        for (var i = 0; i < valueTypes.Length; i++)
        {
            WriteSeparator(i, writer);
            WriteCastSliceReference(i, valueTypes[i], writer);
        }

        WriteUnnestArguments(values, writer);
        writer.Write(" AS ");
        writer.WriteIdentifier(UnnestValuesAlias);
        writer.Write('(');

        for (var i = 0; i < values.Length; i++)
        {
            WriteSeparator(i, writer);
            writer.WriteIdentifier(SliceAlias(i));
        }

        writer.Write(')');
    }

    private static void WriteUnnestArguments(
        ReadOnlySpan<ParameterReference> values,
        SqlTextWriter writer
    )
    {
        writer.Write(" FROM unnest(");

        for (var i = 0; i < values.Length; i++)
        {
            WriteSeparator(i, writer);
            values[i].Accept(writer);
        }

        writer.Write(')');
    }

    /// <summary>What follows the keywords of a select, the same with and without <c>DISTINCT</c>.</summary>
    private static void WriteSelection(Selection selection, SqlTextWriter writer)
    {
        WriteList(selection.Columns, writer);
        writer.Write(" FROM ");
        WriteTable(selection.Table, writer);

        if (selection.Where is { } where)
        {
            WriteWhere(where, writer);
        }

        var orderBy = selection.OrderBy;

        if (!orderBy.IsEmpty)
        {
            writer.Write(" ORDER BY ");

            for (var i = 0; i < orderBy.Length; i++)
            {
                WriteSeparator(i, writer);
                orderBy[i].Accept(writer);
            }
        }

        if (selection.Limit is { } limit)
        {
            writer.Write(" LIMIT ");
            limit.Accept(writer);
        }

        if (selection.Offset is { } offset)
        {
            writer.Write(" OFFSET ");
            offset.Accept(writer);
        }
    }

    /// <summary>The table, each part quoted on its own: <c>"schema"."table"</c>, or <c>"table"</c>.</summary>
    private static void WriteTable(TableName table, SqlTextWriter writer)
    {
        if (table.Schema is { } schema)
        {
            writer.WriteIdentifier(schema);
            writer.Write('.');
        }

        writer.WriteIdentifier(table.Name);
    }

    private static void WriteDatabaseType(DatabaseTypeName databaseType, SqlTextWriter writer)
    {
        if (databaseType.Schema is { } schema)
        {
            writer.WriteIdentifier(schema);
            writer.Write('.');
        }

        writer.WriteIdentifier(databaseType.Name);
    }

    private static void WriteQualifiedColumn(string alias, string column, SqlTextWriter writer)
    {
        writer.WriteIdentifier(alias);
        writer.Write('.');
        writer.WriteIdentifier(column);
    }

    private static string SliceAlias(int index) =>
        string.Concat("c", index.ToString(CultureInfo.InvariantCulture));

    private static void WriteWhere(SqlExpression where, SqlTextWriter writer)
    {
        writer.Write(" WHERE ");
        where.Accept(writer);
    }

    private static void WriteReturning(
        ReadOnlySpan<ColumnReference> returning,
        SqlTextWriter writer
    )
    {
        if (returning.IsEmpty)
        {
            return;
        }

        writer.Write(" RETURNING ");
        WriteList(returning, writer);
    }

    private static void WriteList<TExpression>(
        ReadOnlySpan<TExpression> expressions,
        SqlTextWriter writer
    )
        where TExpression : SqlExpression
    {
        for (var i = 0; i < expressions.Length; i++)
        {
            WriteSeparator(i, writer);
            expressions[i].Accept(writer);
        }
    }

    private static void WriteSeparator(int index, SqlTextWriter writer)
    {
        if (index > 0)
        {
            writer.Write(", ");
        }
    }

    private readonly ref struct Selection(
        TableName table,
        ReadOnlySpan<ColumnReference> columns,
        SqlExpression? where,
        ReadOnlySpan<SqlOrder> orderBy,
        ParameterReference? limit,
        ParameterReference? offset
    )
    {
        public TableName Table { get; } = table;

        public ReadOnlySpan<ColumnReference> Columns { get; } = columns;

        public SqlExpression? Where { get; } = where;

        public ReadOnlySpan<SqlOrder> OrderBy { get; } = orderBy;

        public ParameterReference? Limit { get; } = limit;

        public ParameterReference? Offset { get; } = offset;
    }
}
