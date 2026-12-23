using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Torpor.Sql.Enums;

namespace Torpor.Sql.Schema;

/// <summary>
/// Compares the tables the mappings expect with a database's catalog and collects every mismatch
/// (ADR-0029, Decision 2): it never stops at the first one. Dialect-neutral: the reader that read
/// the catalog judges the column types.
/// </summary>
internal sealed class SchemaComparer
{
    private readonly DatabaseSchema _schema;
    private readonly ISchemaReader _reader;
    private readonly Dictionary<TableName, ExpectedTable> _expected = [];
    private readonly List<SchemaMismatch> _found = [];
    private readonly HashSet<DatabaseTypeName> _typesCompared = [];
    private readonly HashSet<(TableName, string)> _checksCompared = [];

    private SchemaComparer(DatabaseSchema schema, ISchemaReader reader)
    {
        _schema = schema;
        _reader = reader;
    }

    /// <summary>Compares the expected tables and enum columns with the catalog.</summary>
    /// <param name="tables">The tables the mappings use; each table once.</param>
    /// <param name="enumColumns">The enum columns of the mappings (ADR-0021).</param>
    /// <param name="schema">The catalog.</param>
    /// <param name="reader">The reader that read it, which judges column types.</param>
    /// <returns>Every mismatch, ordered by table, then column, then kind; empty when the database matches.</returns>
    public static IReadOnlyList<SchemaMismatch> Compare(
        IEnumerable<ExpectedTable> tables,
        IEnumerable<EnumColumnDefinition> enumColumns,
        DatabaseSchema schema,
        ISchemaReader reader
    )
    {
        ArgumentNullException.ThrowIfNull(tables);
        ArgumentNullException.ThrowIfNull(enumColumns);
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(reader);

        var comparer = new SchemaComparer(schema, reader);

        foreach (var table in tables)
        {
            comparer._expected.TryAdd(table.Table, table);
            comparer.CompareTable(table);
        }

        // A type switch, not a member of the enum columns: Torpor.Sql.Enums stays unaware of the
        // schema comparison, which depends on it.
        foreach (var column in enumColumns)
        {
            switch (column)
            {
                case NativeEnumColumn native:
                    comparer.CompareNativeEnum(native);
                    break;
                case TextEnumColumn text:
                    comparer.CompareCheck(text, text.ConstraintName, text.Labels, null);
                    break;
                case NumericEnumColumn numeric:
                    comparer.CompareCheck(numeric, numeric.ConstraintName, null, numeric.Values);
                    break;
                case FlagsEnumColumn flags:
                    // By presence only: the mask cannot be read back from the normalized definition.
                    comparer.CompareCheck(flags, flags.ConstraintName, null, null);
                    break;
            }
        }

        return
        [
            .. comparer
                ._found.OrderBy(mismatch => mismatch.Table.ToString(), StringComparer.Ordinal)
                .ThenBy(mismatch => mismatch.Column ?? "", StringComparer.Ordinal)
                .ThenBy(mismatch => mismatch.Kind),
        ];
    }

    /// <summary>Compares the native enum type of a column: it exists and has exactly the mapping's labels. Each type once.</summary>
    /// <param name="column">The enum column.</param>
    private void CompareNativeEnum(NativeEnumColumn column)
    {
        if (!_expected.TryGetValue(column.Table, out var table) || !_typesCompared.Add(column.Type))
        {
            return;
        }

        if (_schema.Find(column.Type) is not { } type)
        {
            Report(
                SchemaMismatchKind.MissingEnumType,
                table,
                column.Column,
                $"Native enum type '{column.Type}' of column '{column.Column}' of table '{column.Table}' (entity '{table.Entity}') does not exist."
            );

            return;
        }

        if (!type.Labels.ToHashSet(StringComparer.Ordinal).SetEquals(column.Labels))
        {
            Report(
                SchemaMismatchKind.EnumTypeLabels,
                table,
                column.Column,
                $"Native enum type '{type.Name}' of column '{column.Column}' of table '{column.Table}' (entity '{table.Entity}') has the labels {List(type.Labels)}; the mapping declares {List(column.Labels)}{Difference(column.Labels, type.Labels)}."
            );
        }
    }

    /// <summary>
    /// Compares the check constraint of a numeric, flags or text enum column: it is on the table,
    /// involves the column and, when values are given, lists exactly those. Each constraint once.
    /// </summary>
    /// <param name="column">The enum column.</param>
    /// <param name="constraint">The constraint name ADR-0021 gives it.</param>
    /// <param name="labels">The labels it must list, for a text enum; otherwise null.</param>
    /// <param name="values">The values it must list, for a numeric enum; otherwise null.</param>
    private void CompareCheck(
        EnumColumnDefinition column,
        string constraint,
        IReadOnlyList<string>? labels,
        IReadOnlyList<long>? values
    )
    {
        if (
            !_expected.TryGetValue(column.Table, out var table)
            || _schema.Find(column.Table) is not [var first, ..]
            || !first.IsTable
            || !_checksCompared.Add((column.Table, constraint))
        )
        {
            return;
        }

        var actualTable = first.Table;
        var check = _schema.FindCheck(actualTable, constraint);

        if (check is null || !check.Columns.Contains(column.Column, StringComparer.Ordinal))
        {
            Report(
                SchemaMismatchKind.MissingEnumConstraint,
                table,
                column.Column,
                $"Check constraint '{constraint}' of table '{actualTable}' (entity '{table.Entity}') {(check is null ? "does not exist" : "does not involve column '" + column.Column + "'")}; it keeps column '{column.Column}' to the values of its enum."
            );

            return;
        }

        if (
            labels is not null
            && !check.TextValues.ToHashSet(StringComparer.Ordinal).SetEquals(labels)
        )
        {
            Report(
                SchemaMismatchKind.EnumConstraintValues,
                table,
                column.Column,
                $"Check constraint '{constraint}' of table '{actualTable}' (entity '{table.Entity}') lists {List(check.TextValues)}; the mapping of column '{column.Column}' declares {List(labels)}{Difference(labels, check.TextValues)}."
            );
        }

        if (values is not null && !check.IntegerValues.ToHashSet().SetEquals(values))
        {
            var listed = check.IntegerValues.Select(Text).ToList();
            var declared = values.Select(Text).ToList();

            Report(
                SchemaMismatchKind.EnumConstraintValues,
                table,
                column.Column,
                $"Check constraint '{constraint}' of table '{actualTable}' (entity '{table.Entity}') lists {List(listed)}; the mapping of column '{column.Column}' declares {List(declared)}{Difference(declared, listed)}."
            );
        }
    }

    private void CompareTable(ExpectedTable table)
    {
        if (_schema.Find(table.Table) is not { Count: > 0 } columns)
        {
            var where = table.Table.Schema is null
                ? $" in the search path ({string.Join(", ", _schema.SearchPath)})"
                : "";

            Report(
                SchemaMismatchKind.MissingTable,
                table,
                null,
                $"Table '{table.Table}' of entity '{table.Entity}' does not exist{where}."
            );

            return;
        }

        var actualTable = columns[0].Table;
        var byName = new Dictionary<string, DatabaseColumn>(StringComparer.Ordinal);

        foreach (var column in columns)
        {
            byName[column.Name] = column;
        }

        foreach (var expected in table.Columns)
        {
            var where =
                $"Column '{expected.Name}' of table '{actualTable}' (entity '{table.Entity}')";

            if (!byName.TryGetValue(expected.Name, out var actual))
            {
                Report(
                    SchemaMismatchKind.MissingColumn,
                    table,
                    expected.Name,
                    $"{where} does not exist."
                );

                continue;
            }

            if (
                expected.OnlyWriter is { } writer
                && actual.RequiresValue
                && !RejectsTheNullOfAMember(expected, actual)
            )
            {
                Report(
                    SchemaMismatchKind.UnmappedRequiredColumn,
                    table,
                    expected.Name,
                    $"{where} is NOT NULL without a default, and in the class hierarchy {writer} write it but not every insert does, {PartialWriterAdvice(table, expected)}"
                );
            }

            if (expected.Definition is { } definition)
            {
                CompareColumn(table, expected, definition, actual, where);
            }
        }

        foreach (var column in columns)
        {
            if (column.RequiresValue && !table.Contains(column.Name))
            {
                Report(
                    SchemaMismatchKind.UnmappedRequiredColumn,
                    table,
                    column.Name,
                    $"Column '{column.Name}' of table '{actualTable}' (entity '{table.Entity}') is NOT NULL without a default, and no mapping writes it: every INSERT into the table fails."
                );
            }
        }
    }

    private void CompareColumn(
        ExpectedTable table,
        ExpectedColumn expected,
        ColumnDefinition definition,
        DatabaseColumn actual,
        string where
    )
    {
        if (definition.DatabaseType is { } named)
        {
            if (!HasType(named, actual))
            {
                Report(
                    SchemaMismatchKind.ColumnType,
                    table,
                    expected.Name,
                    $"{where} is {actual.TypeDisplay}; the mapping binds it as {named}."
                );
            }
        }
        else if (!_reader.Stores(definition, actual))
        {
            Report(
                SchemaMismatchKind.ColumnType,
                table,
                expected.Name,
                $"{where} is {actual.TypeDisplay}; the mapping stores {definition.ProviderType}, which needs {_reader.Describe(definition)}."
            );
        }

        if (!expected.ComparesNullability || actual.IsNullable is not { } nullable)
        {
            return;
        }

        if (nullable && !definition.IsNullable)
        {
            Report(
                SchemaMismatchKind.ColumnAllowsNull,
                table,
                expected.Name,
                $"{where} accepts NULL, but its member cannot hold null: loading a row where it is NULL fails."
            );
        }
        else if (!nullable && definition.IsNullable)
        {
            var partialWriterNote =
                expected.OnlyWriter is { } writer && actual.RequiresValue
                    ? $" '{MapperOf(table, expected)}' maps it, and in the class hierarchy {writer} write it but not every insert does, so making that member required alone does not fix it. Make the column nullable, or make the member required and give the column a default."
                    : "";

            Report(
                SchemaMismatchKind.ColumnRejectsNull,
                table,
                expected.Name,
                $"{where} is NOT NULL, but its member can hold null: writing null fails.{partialWriterNote}"
            );
        }
    }

    /// <summary>
    /// Whether a column has the type the binder names: the very type when the mapping qualifies it;
    /// otherwise the native enum type the search path resolves the name to, or a type of that name.
    /// </summary>
    private bool HasType(DatabaseTypeName named, DatabaseColumn actual)
    {
        if (named.Schema is not null)
        {
            return actual.Type == named;
        }

        return _schema.Find(named) is { } resolved
            ? actual.Type == resolved.Name
            : string.Equals(actual.Type.Name, named.Name, StringComparison.Ordinal);
    }

    private void Report(
        SchemaMismatchKind kind,
        ExpectedTable table,
        string? column,
        string message
    ) => _found.Add(new SchemaMismatch(kind, table.Table, column, table.Entity, message));

    // Reported as ColumnRejectsNull, whose fix, a nullable column, serves the partial writer too.
    private static bool RejectsTheNullOfAMember(ExpectedColumn expected, DatabaseColumn actual) =>
        expected is { ComparesNullability: true, Definition.IsNullable: true }
        && actual.IsNullable is false;

    // A member that cannot hold null would turn a column that is merely nullable into ColumnAllowsNull.
    private static string PartialWriterAdvice(ExpectedTable table, ExpectedColumn expected) =>
        expected is { ComparesNullability: true, Definition.IsNullable: false }
            ? $"so an insert that leaves it out fails. '{MapperOf(table, expected)}' maps it with a member that cannot hold null: make that member and the column nullable, or give the column a default."
            : "so it must be nullable or have a default.";

    // The entity whose declaration validation compares, which need not be the one that names the table.
    private static string MapperOf(ExpectedTable table, ExpectedColumn expected) =>
        table
            .Declarations.First(declared =>
                declared.Origin == ColumnOrigin.Mapped
                && string.Equals(declared.Column.Name, expected.Name, StringComparison.Ordinal)
            )
            .Entity;

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static string List(IEnumerable<string> values) => $"[{string.Join(", ", values)}]";

    private static string Difference(IEnumerable<string> declared, IEnumerable<string> actual)
    {
        var missing = declared.Except(actual, StringComparer.Ordinal).ToList();
        var extra = actual.Except(declared, StringComparer.Ordinal).ToList();
        var parts = new List<string>();

        if (missing.Count > 0)
        {
            parts.Add($"missing {List(missing)}");
        }

        if (extra.Count > 0)
        {
            parts.Add($"not declared {List(extra)}");
        }

        return parts.Count == 0 ? "" : $" ({string.Join("; ", parts)})";
    }
}
