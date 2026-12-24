using Torpor.Sql.Syntax;

namespace Torpor.Sql.Dialects;

/// <summary>The join writes of many rows in one statement (ADR-0035, Slice 5).</summary>
public sealed partial class PostgreSqlDialect : IJoinArrayDialect
{
    private const string JoinArrayTargetAlias = "j";

    /// <inheritdoc />
    void IJoinArrayDialect.WriteArrayInsert(JoinArrayShape shape, SqlTextWriter writer)
    {
        writer.Write("INSERT INTO ");
        WriteTable(shape.Table, writer);
        writer.Write(" (");

        for (var i = 0; i < shape.Columns.Length; i++)
        {
            WriteSeparator(i, writer);
            writer.WriteIdentifier(shape.Columns[i]);
        }

        if (shape.TenantColumn is { } tenant)
        {
            writer.Write(", ");
            writer.WriteIdentifier(tenant);
        }

        writer.Write(") SELECT ");

        for (var i = 0; i < shape.Columns.Length; i++)
        {
            WriteSeparator(i, writer);
            WriteArrayValue(shape, i, writer);
        }

        if (shape.TenantColumn is not null)
        {
            writer.Write(", ");
            writer.WriteParameter(shape.Columns.Length);
        }

        writer.Write(" FROM ");
        WriteArraySource(shape, ordinality: false, writer);
    }

    /// <inheritdoc />
    void IJoinArrayDialect.WriteArrayDelete(JoinArrayShape shape, SqlTextWriter writer)
    {
        writer.Write("DELETE FROM ");
        WriteTable(shape.Table, writer);
        writer.Write(" AS ");
        writer.WriteIdentifier(JoinArrayTargetAlias);
        writer.Write(" USING ");
        WriteArraySource(shape, ordinality: true, writer);
        writer.Write(" WHERE ");

        for (var i = 0; i < shape.Columns.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(" AND ");
            }

            WriteQualifiedColumn(JoinArrayTargetAlias, shape.Columns[i], writer);
            writer.Write(" = ");
            WriteArrayValue(shape, i, writer);
        }

        if (shape.TenantColumn is { } tenant)
        {
            writer.Write(" AND ");
            WriteQualifiedColumn(JoinArrayTargetAlias, tenant, writer);
            writer.Write(" = ");
            writer.WriteParameter(shape.Columns.Length);
        }

        writer.Write(" RETURNING ");
        WriteQualifiedColumn(UnnestValuesAlias, UnnestOrdinalAlias, writer);
    }

    private static void WriteArrayValue(JoinArrayShape shape, int column, SqlTextWriter writer)
    {
        WriteQualifiedColumn(UnnestValuesAlias, SliceAlias(column), writer);

        if (shape.Casts[column] is { } cast)
        {
            writer.Write("::");
            WriteDatabaseType(cast, writer);
        }
    }

    /// <summary>Writes <c>unnest($1, ...) [WITH ORDINALITY] AS "v"("c0", ...[, "ord"])</c>.</summary>
    private static void WriteArraySource(
        JoinArrayShape shape,
        bool ordinality,
        SqlTextWriter writer
    )
    {
        writer.Write("unnest(");

        for (var i = 0; i < shape.Columns.Length; i++)
        {
            WriteSeparator(i, writer);
            writer.WriteParameter(i);
        }

        writer.Write(ordinality ? ") WITH ORDINALITY AS " : ") AS ");
        writer.WriteIdentifier(UnnestValuesAlias);
        writer.Write('(');

        for (var i = 0; i < shape.Columns.Length; i++)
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
}
