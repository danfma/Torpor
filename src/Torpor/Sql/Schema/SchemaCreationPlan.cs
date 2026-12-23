using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Sql.Dialects;
using Torpor.Sql.Enums;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Schema;

/// <summary>
/// Orders the statements of a creation script (ADR-0040, Decision 7): schemas, enum types, tables,
/// enum checks, foreign keys, indexes; inside each group by schema, table and name, all ordinal. The
/// core builds the nodes and the dialect writes them.
/// </summary>
internal sealed class SchemaCreationPlan
{
    private readonly SqlRenderer _renderer;
    private readonly ISchemaDdlDialect _schema;

    private SchemaCreationPlan(ISqlDialect dialect, ISchemaDdlDialect schema)
    {
        _renderer = new SqlRenderer(dialect, PlaceholderStyle.Positional);
        _schema = schema;
    }

    private DdlStatement CreateSchema(string schema) =>
        new CreateSchemaDdl(schema, _renderer.Render(CreateSchemaStatement.Of(schema)));

    private DdlStatement CreateTable(ExpectedTable table)
    {
        var columns = ScriptedColumns.Of(table).Select(DeclarationOf);

        var statement = table.PrimaryKey is { } key
            ? CreateTableStatement.Of(
                table.Table,
                columns,
                PrimaryKeyDeclaration.Of(key.Name, key.Columns)
            )
            : CreateTableStatement.Of(table.Table, columns);

        return new CreateTableDdl(table.Table, _renderer.Render(statement));
    }

    private ColumnDeclaration DeclarationOf(DeclaredColumn declared)
    {
        // Refused already when a column has no definition or no type.
        var definition = declared.Column.Definition!;
        var type = ColumnTypeChoice.For(_schema, definition)!;

        return ColumnDeclaration.Of(declared.Column.Name, type, definition.IsNullable);
    }

    private IEnumerable<DdlStatement> ForeignKeys(ExpectedTable table) =>
        table
            .ForeignKeys.OrderBy(foreignKey => foreignKey.Name, StringComparer.Ordinal)
            .Select(foreignKey => new AddForeignKeyDdl(
                table.Table,
                foreignKey.Name,
                foreignKey.Target,
                _renderer.Render(
                    AddForeignKeyStatement.Of(
                        table.Table,
                        foreignKey.Name,
                        foreignKey.Columns,
                        foreignKey.Target,
                        foreignKey.TargetColumns
                    )
                )
            ));

    private IEnumerable<DdlStatement> Indexes(ExpectedTable table) =>
        table
            .Indexes.OrderBy(index => index.Name, StringComparer.Ordinal)
            .Select(index => new CreateIndexDdl(
                table.Table,
                index.Name,
                _renderer.Render(CreateIndexStatement.Of(table.Table, index.Name, index.Columns))
            ));

    /// <summary>Writes the script of what the mappings need.</summary>
    /// <param name="dialect">The dialect that writes it.</param>
    /// <param name="tables">The tables, each once.</param>
    /// <param name="enumColumns">The enum columns (ADR-0021).</param>
    /// <param name="schemas">The schemas the mappings name, sorted.</param>
    /// <param name="joinTables">The join tables of the many-to-many collections, each refused.</param>
    /// <returns>The script.</returns>
    /// <exception cref="InvalidOperationException">The script cannot be written (Decision 6).</exception>
    public static SchemaCreationScript Write(
        ISqlDialect dialect,
        IReadOnlyList<ExpectedTable> tables,
        IEnumerable<EnumColumnDefinition> enumColumns,
        IEnumerable<string> schemas,
        IEnumerable<(string Collection, TableName Table)> joinTables
    )
    {
        var schema = Require(dialect);
        var enums = new EnumDdlPlan(dialect);

        var columns = enumColumns.ToList();

        foreach (var column in columns)
        {
            column.AddTo(enums);
        }

        SchemaRefusals.ThrowIfAny(schema, tables, enums, columns, joinTables);

        var plan = new SchemaCreationPlan(dialect, schema);

        var sorted = tables
            .OrderBy(table => table.Table.Schema ?? "", StringComparer.Ordinal)
            .ThenBy(table => table.Table.Name, StringComparer.Ordinal)
            .ToList();

        return new SchemaCreationScript([
            .. schemas.Where(name => !schema.IsBuiltInSchema(name)).Select(plan.CreateSchema),
            .. enums.Types,
            .. sorted.Select(plan.CreateTable),
            .. enums.Constraints,
            .. sorted.SelectMany(plan.ForeignKeys),
            .. sorted.SelectMany(plan.Indexes),
        ]);
    }

    /// <summary>The dialect as one that can write a script, checked before anything else.</summary>
    /// <exception cref="InvalidOperationException">It cannot.</exception>
    private static ISchemaDdlDialect Require(ISqlDialect dialect) =>
        dialect as ISchemaDdlDialect
        ?? throw new InvalidOperationException(
            $"The dialect '{dialect.GetType().Name}' cannot write a schema creation script."
        );
}
