using System;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Dialects;

/// <summary>The schema creation script of PostgreSQL (ADR-0040, Decisions 3 and 7).</summary>
public sealed partial class PostgreSqlDialect : ISchemaDdlDialect
{
    /// <inheritdoc />
    public string? DefaultTypeOf(Type providerType)
    {
        ArgumentNullException.ThrowIfNull(providerType);

        if (providerType == typeof(byte[]))
        {
            return "bytea";
        }

        if (providerType.IsSZArray)
        {
            var elementType = providerType.GetElementType()!;

            // A nullable element is stored as its type: an array column accepts NULL elements.
            return
                DefaultTypeOf(Nullable.GetUnderlyingType(elementType) ?? elementType) is { } element
                ? element + "[]"
                : null;
        }

        return ScalarTypeOf(providerType);
    }

    /// <inheritdoc />
    public bool IsBuiltInType(DatabaseTypeName type) =>
        type == DatabaseTypeName.From(JsonbTypeName.Value);

    /// <inheritdoc />
    public void Write(CreateSchemaStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("CREATE SCHEMA IF NOT EXISTS ");
        writer.WriteIdentifier(statement.Schema);
    }

    /// <inheritdoc />
    public void Write(CreateTableStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("CREATE TABLE ");
        WriteTable(statement.Table, writer);
        writer.Write(" (");

        for (var index = 0; index < statement.Columns.Count; index++)
        {
            writer.Write(index == 0 ? "\n    " : ",\n    ");
            WriteColumn(statement.Columns[index], writer);
        }

        if (statement.PrimaryKey is { } key)
        {
            writer.Write(",\n    CONSTRAINT ");
            writer.WriteIdentifier(key.Name);
            writer.Write(" PRIMARY KEY ");
            WriteColumnList(key.Columns, writer);
        }

        writer.Write("\n)");
    }

    /// <inheritdoc />
    public void Write(AddForeignKeyStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("ALTER TABLE ");
        WriteTable(statement.Table, writer);
        writer.Write(" ADD CONSTRAINT ");
        writer.WriteIdentifier(statement.ConstraintName);
        writer.Write(" FOREIGN KEY ");
        WriteColumnList(statement.Columns, writer);
        writer.Write(" REFERENCES ");
        WriteTable(statement.Target, writer);
        writer.Write(' ');
        WriteColumnList(statement.TargetColumns, writer);
    }

    /// <inheritdoc />
    public void Write(CreateIndexStatement statement, SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(statement);
        ArgumentNullException.ThrowIfNull(writer);

        writer.Write("CREATE INDEX ");
        writer.WriteIdentifier(statement.IndexName);
        writer.Write(" ON ");
        WriteTable(statement.Table, writer);
        writer.Write(' ');
        WriteColumnList(statement.Columns, writer);
    }

    private static string? ScalarTypeOf(Type type) =>
        type switch
        {
            _ when type == typeof(bool) => "boolean",
            _ when type == typeof(byte) || type == typeof(sbyte) || type == typeof(short) =>
                "smallint",
            _ when type == typeof(int) => "integer",
            _ when type == typeof(long) => "bigint",
            _ when type == typeof(float) => "real",
            _ when type == typeof(double) => "double precision",
            _ when type == typeof(decimal) => "numeric",
            _ when type == typeof(string) || type == typeof(char) => "text",
            _ when type == typeof(Guid) => "uuid",
            _ when type == typeof(DateTime) || type == typeof(DateTimeOffset) =>
                "timestamp with time zone",
            _ when type == typeof(DateOnly) => "date",
            _ when type == typeof(TimeOnly) => "time without time zone",
            _ when type == typeof(TimeSpan) => "interval",
            _ => null,
        };

    private static void WriteColumn(ColumnDeclaration column, SqlTextWriter writer)
    {
        writer.WriteIdentifier(column.Name);
        writer.Write(' ');

        WriteColumnType(column.Type, writer);

        if (!column.IsNullable)
        {
            writer.Write(" NOT NULL");
        }
    }

    private static void WriteColumnType(ColumnType type, SqlTextWriter writer)
    {
        switch (type)
        {
            case NamedColumnType named:
                WriteDatabaseType(named.Name, writer);
                break;
            case TextColumnType text:
                writer.Write(text.Text);
                break;
            default:
                throw new ArgumentException($"Unknown column type '{type.GetType().Name}'.");
        }
    }

    private static void WriteColumnList(KeyColumns columns, SqlTextWriter writer)
    {
        writer.Write('(');

        for (var index = 0; index < columns.Count; index++)
        {
            WriteSeparator(index, writer);
            writer.WriteIdentifier(columns[index]);
        }

        writer.Write(')');
    }
}
