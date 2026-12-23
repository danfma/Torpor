using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Sql.Enums;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Schema;

/// <summary>
/// Everything in the mappings a creation script cannot say (ADR-0040, Decision 6): it is all
/// collected, so one run lists every problem, and nothing is guessed.
/// </summary>
internal sealed class SchemaRefusals
{
    private readonly ISchemaDdlDialect _dialect;
    private readonly HashSet<string> _problems = new(StringComparer.Ordinal);
    private readonly ScriptedNames _names = new();
    private readonly HashSet<DatabaseTypeName> _created;

    // Columns already reported for having two types, which their foreign keys do not repeat.
    private readonly HashSet<ColumnAddress> _twoTypes = [];

    private SchemaRefusals(ISchemaDdlDialect dialect, EnumDdlPlan enums)
    {
        _dialect = dialect;
        _created = [.. enums.Types.Select(type => type.Type)];
    }

    private void Check(ExpectedTable table)
    {
        foreach (var root in table.HierarchyRoots)
        {
            _problems.Add(
                $"Entity '{root}' is the root of a class hierarchy, which the script does not support yet."
            );
        }

        CheckNames(table);
        CheckColumns(table);
        CheckKey(table);

        foreach (var conflict in table.UnreferenceableOwners)
        {
            _problems.Add(
                $"The collection '{conflict.Collection}' of tenant-owned '{conflict.Owner}' needs a tenant column on table '{table.Table}' of global '{conflict.Child}' for its foreign key."
            );
        }
    }

    private void CheckNames(ExpectedTable table)
    {
        var name = table.Table;
        var description = $"table '{name}'";

        _names.Relation(name.Schema, name.Name, description);
        _names.Type(name.Schema, name.Name, description);
        _names.Mapped(name.Name, description);

        if (name.Schema is { } schema)
        {
            CheckSchema(schema);
        }
        else if (_dialect.IsCatalogRelationName(name.Name))
        {
            _problems.Add(
                $"Table '{name}' has no schema and has the name of a relation of the database's catalog, which a statement finds first: give the table a schema."
            );
        }

        if (table.PrimaryKey is { } key)
        {
            _names.Relation(name.Schema, key.Name, $"primary key of {description}");
            _names.Constraint(name, key.Name, $"primary key of {description}");
        }

        foreach (var foreignKey in table.ForeignKeys)
        {
            _names.Constraint(name, foreignKey.Name, $"foreign key of {description}");
        }

        foreach (var index in table.Indexes)
        {
            _names.Relation(name.Schema, index.Name, $"index of {description}");
        }
    }

    private void CheckSchema(string schema)
    {
        _names.Mapped(schema, $"schema '{schema}'");

        if (_dialect.IsReservedSchemaName(schema))
        {
            _problems.Add(
                $"Schema '{schema}' has a name that the database keeps for itself: name another."
            );
        }
    }

    private void CheckColumns(ExpectedTable table)
    {
        foreach (var declared in ScriptedColumns.Of(table))
        {
            var column = declared.Column.Name;

            _names.Mapped(column, $"column of table '{table.Table}'");
            CheckType(table, declared);
        }

        CheckDeclarations(table);
    }

    private void CheckType(ExpectedTable table, DeclaredColumn declared)
    {
        if (declared.Column.Definition is not { } definition)
        {
            return;
        }

        if (definition.DatabaseType is { } type)
        {
            _names.Mapped(type.Name, $"type '{type}'");

            if (type.Schema is { } schema)
            {
                _names.Mapped(schema, $"schema '{schema}'");
            }

            if (!_created.Contains(type) && !_dialect.IsBuiltInType(type))
            {
                _problems.Add(
                    $"Column '{declared.Column.Name}' of table '{table.Table}' has the database type '{type}'. The script creates only the types that the mappings register, and one other type refuses the whole script: generate it from a factory without the mapping that declares '{declared.Entity}' and the mappings that reference it, and write their tables by hand."
                );
            }
        }
        else if (ColumnTypeChoice.For(_dialect, definition) is null)
        {
            _problems.Add(
                $"Column '{declared.Column.Name}' of table '{table.Table}' ('{declared.Entity}') stores '{definition.ProviderType}', which has no default database type."
            );
        }
    }

    /// <summary>What the entities of a table say about their columns, the shared ones included.</summary>
    private void CheckDeclarations(ExpectedTable table)
    {
        // Mapped declarations come first, so a column an entity maps is the one the others meet.
        var first = new Dictionary<string, DeclaredColumn>(StringComparer.Ordinal);

        foreach (var declared in ScriptedColumns.Created(table))
        {
            if (declared.Origin == ColumnOrigin.Mapped)
            {
                CheckMapped(table, first, declared);
            }
            else
            {
                CheckAdded(table, first, declared);
            }
        }
    }

    private void CheckMapped(
        ExpectedTable table,
        Dictionary<string, DeclaredColumn> first,
        DeclaredColumn declared
    )
    {
        if (declared.Column.Definition is not { } definition)
        {
            _problems.Add(
                $"Entity '{declared.Entity}' has no column definitions, so the column types of table '{table.Table}' are unknown."
            );
        }
        else if (!first.TryAdd(declared.Column.Name, declared))
        {
            var kept = first[declared.Column.Name];
            var expected = kept.Column.Definition!;
            var hasTwoTypes = !HaveOneType(expected, definition);

            if (hasTwoTypes)
            {
                _twoTypes.Add(ColumnAddress.Of(table.Table, declared.Column.Name));
            }

            if (hasTwoTypes || expected.IsNullable != definition.IsNullable)
            {
                _problems.Add(
                    $"Entities '{kept.Entity}' and '{declared.Entity}' map table '{table.Table}' and disagree about column '{declared.Column.Name}'."
                );
            }
        }
    }

    /// <summary>
    /// A column a collection or an element table adds takes its definition from the owner, so it is
    /// reported only when it has another type than the column of that name: a foreign key over it
    /// would not be accepted. Its nullability is not compared.
    /// </summary>
    private void CheckAdded(
        ExpectedTable table,
        Dictionary<string, DeclaredColumn> first,
        DeclaredColumn added
    )
    {
        if (
            added.Column.Definition is { } definition
            && !first.TryAdd(added.Column.Name, added)
            && !HaveOneType(first[added.Column.Name].Column.Definition!, definition)
        )
        {
            _twoTypes.Add(ColumnAddress.Of(table.Table, added.Column.Name));

            _problems.Add(
                $"Column '{added.Column.Name}' of table '{table.Table}' has one type for '{first[added.Column.Name].Entity}' and another for the key of a collection of '{added.Entity}'."
            );
        }
    }

    private void CheckKey(ExpectedTable table)
    {
        var keys = table.DeclaredKeys.OrderBy(key => key.Entity, StringComparer.Ordinal).ToList();

        foreach (var other in keys.Skip(1).Where(key => !key.Columns.Equals(keys[0].Columns)))
        {
            _problems.Add(
                $"Entities '{keys[0].Entity}' and '{other.Entity}' map table '{table.Table}' and disagree about its primary key."
            );
        }
    }

    /// <summary>
    /// Checks the two columns of every pair of every foreign key: the script creates both, and it
    /// requires one type of them.
    /// </summary>
    private void CheckForeignKeys(IReadOnlyList<ExpectedTable> tables, ScriptedDefinitions scripted)
    {
        foreach (var table in tables)
        {
            foreach (var foreignKey in table.ForeignKeys)
            {
                CheckPairs(table.Table, foreignKey, scripted);
            }
        }
    }

    private void CheckPairs(
        TableName table,
        ExpectedForeignKey foreignKey,
        ScriptedDefinitions scripted
    )
    {
        for (var position = 0; position < foreignKey.Columns.Count; position++)
        {
            var referencing = ColumnAddress.Of(table, foreignKey.Columns[position]);

            var referenced = ColumnAddress.Of(
                foreignKey.Target,
                foreignKey.TargetColumns[position]
            );

            // Both sides are reported, so one run names every column that is missing.
            var isReferencingMissing = ReportIfNotCreated(referencing, foreignKey, scripted);
            var isReferencedMissing = ReportIfNotCreated(referenced, foreignKey, scripted);

            if (!isReferencingMissing && !isReferencedMissing)
            {
                CheckPairTypes(referencing, referenced, foreignKey, scripted);
            }
        }
    }

    private bool ReportIfNotCreated(
        ColumnAddress column,
        ExpectedForeignKey foreignKey,
        ScriptedDefinitions scripted
    )
    {
        if (scripted.Creates(column))
        {
            return false;
        }

        _problems.Add(
            $"Column '{column.Column}' of table '{column.Table}' is in foreign key '{foreignKey.Name}', and the script does not create it."
        );

        return true;
    }

    private void CheckPairTypes(
        ColumnAddress referencing,
        ColumnAddress referenced,
        ExpectedForeignKey foreignKey,
        ScriptedDefinitions scripted
    )
    {
        if (_twoTypes.Contains(referencing) || _twoTypes.Contains(referenced))
        {
            return;
        }

        // A column without a definition or a type is refused on its own.
        if (
            TypeNameOf(scripted[referencing]) is { } type
            && TypeNameOf(scripted[referenced]) is { } target
            && type != target
        )
        {
            _problems.Add(
                $"Column '{referencing.Column}' of table '{referencing.Table}' is '{type.Text}' and column '{referenced.Column}' of table '{referenced.Table}' is '{target.Text}', so foreign key '{foreignKey.Name}' cannot reference it: the script requires one type on both sides."
            );
        }
    }

    private void CheckEnumColumns(
        IReadOnlyList<EnumColumnDefinition> columns,
        ScriptedDefinitions scripted
    )
    {
        foreach (var column in columns)
        {
            if (!scripted.HasTable(column.Table))
            {
                _problems.Add(
                    $"The enum column '{column.Column}' is on table '{column.Table}', which no mapping uses."
                );
            }
            else if (!scripted.Creates(ColumnAddress.Of(column.Table, column.Column)))
            {
                _problems.Add(
                    $"The enum column '{column.Column}' of table '{column.Table}' is a column that the script does not create."
                );
            }
        }
    }

    private void CheckEnums(EnumDdlPlan enums)
    {
        _problems.UnionWith(enums.Conflicts);

        foreach (var type in enums.Types)
        {
            var description = $"enum type '{type.Type}'";

            _names.Type(type.Type.Schema, type.Type.Name, description);
            _names.Mapped(type.Type.Name, $"type '{type.Type}'");

            if (type.Type.Schema is { } schema)
            {
                CheckSchema(schema);
            }
            else if (_dialect.IsCatalogTypeName(type.Type.Name))
            {
                _problems.Add(
                    $"The {description} has no schema and has the name of a type of the database's catalog, which its columns would get: name it with its schema, as in 'public.{type.Type.Name}'."
                );
            }
        }

        foreach (var check in enums.Constraints)
        {
            var description = $"check of table '{check.Table}'";

            _names.Constraint(check.Table, check.ConstraintName, description);
            _names.Mapped(check.ConstraintName, description);
        }
    }

    private void CheckJoinTables(IEnumerable<(string Collection, TableName Table)> joinTables)
    {
        foreach (var (collection, table) in joinTables)
        {
            _problems.Add(
                $"The collection '{collection}' is a many-to-many over the join table '{table}', and join tables are not created yet."
            );
        }
    }

    /// <summary>Refuses the mappings, listing every problem in ordinal order.</summary>
    /// <exception cref="InvalidOperationException">There is a problem.</exception>
    public static void ThrowIfAny(
        ISchemaDdlDialect dialect,
        IReadOnlyList<ExpectedTable> tables,
        EnumDdlPlan enums,
        IReadOnlyList<EnumColumnDefinition> enumColumns,
        IEnumerable<(string Collection, TableName Table)> joinTables
    )
    {
        var refusals = new SchemaRefusals(dialect, enums);

        foreach (var table in tables)
        {
            refusals.Check(table);
        }

        var scripted = ScriptedDefinitions.Of(tables);

        refusals.CheckForeignKeys(tables, scripted);
        refusals.CheckEnumColumns(enumColumns, scripted);
        refusals.CheckEnums(enums);
        refusals.CheckJoinTables(joinTables);
        refusals._problems.UnionWith(refusals._names.Problems());

        var count = refusals._problems.Count;

        if (count == 0)
        {
            return;
        }

        var lines = refusals._problems.Order(StringComparer.Ordinal).Select(line => "\n- " + line);

        throw new InvalidOperationException(
            $"The schema creation script cannot be written ({count} {(count == 1 ? "problem" : "problems")}):{string.Concat(lines)}"
        );
    }

    private bool HaveOneType(ColumnDefinition one, ColumnDefinition other)
    {
        var type = TypeNameOf(one);

        // Two provider types without a default type are not one type for that.
        return type == TypeNameOf(other)
            && (type is not null || one.ProviderType == other.ProviderType);
    }

    private ColumnTypeName? TypeNameOf(ColumnDefinition? definition) =>
        definition is null ? null : ColumnTypeChoice.NameOf(_dialect, definition);
}
