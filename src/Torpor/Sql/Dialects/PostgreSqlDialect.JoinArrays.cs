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
            WriteCastSliceReference(i, shape.Casts[i], writer);
        }

        if (shape.TenantColumn is not null)
        {
            writer.Write(", ");
            writer.WriteParameter(shape.Columns.Length);
        }

        writer.Write(" FROM ");
        WriteUnnestSource(shape.Columns.Length, ordinality: false, writer);
    }

    /// <inheritdoc />
    void IJoinArrayDialect.WriteArrayDelete(JoinArrayShape shape, SqlTextWriter writer)
    {
        writer.Write("DELETE FROM ");
        WriteTable(shape.Table, writer);
        writer.Write(" AS ");
        writer.WriteIdentifier(JoinArrayTargetAlias);
        writer.Write(" USING ");
        WriteUnnestSource(shape.Columns.Length, ordinality: true, writer);
        writer.Write(" WHERE ");

        for (var i = 0; i < shape.Columns.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(" AND ");
            }

            WriteQualifiedColumn(JoinArrayTargetAlias, shape.Columns[i], writer);
            writer.Write(" = ");
            WriteCastSliceReference(i, shape.Casts[i], writer);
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
}
