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

    private SchemaRefusals(ISchemaDdlDialect dialect) => _dialect = dialect;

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
            _names.Mapped(schema, $"schema '{schema}'");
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

        foreach (var declared in ScriptedColumns.InOrder(table))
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

            if (!HaveOneType(expected, definition) || expected.IsNullable != definition.IsNullable)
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

    private void CheckEnums(EnumDdlPlan enums, IReadOnlyList<ExpectedTable> tables)
    {
        var created = tables.Select(table => table.Table).ToHashSet();

        _problems.UnionWith(enums.Conflicts);

        foreach (var type in enums.Types)
        {
            var description = $"enum type '{type.Type}'";

            _names.Type(type.Type.Schema, type.Type.Name, description);
            _names.Mapped(type.Type.Name, $"type '{type.Type}'");

            if (type.Type.Schema is { } schema)
            {
                _names.Mapped(schema, $"schema '{schema}'");
            }
        }

        foreach (var check in enums.Constraints)
        {
            _names.Constraint(check.Table, check.ConstraintName, $"check of table '{check.Table}'");

            if (!created.Contains(check.Table))
            {
                _problems.Add(
                    $"The check '{check.ConstraintName}' is on table '{check.Table}', which no mapping uses."
                );
            }
        }
    }

    /// <summary>Refuses the mappings, listing every problem in ordinal order.</summary>
    /// <exception cref="InvalidOperationException">There is a problem.</exception>
    public static void ThrowIfAny(
        ISchemaDdlDialect dialect,
        IReadOnlyList<ExpectedTable> tables,
        EnumDdlPlan enums
    )
    {
        var refusals = new SchemaRefusals(dialect);

        foreach (var table in tables)
        {
            refusals.Check(table);
        }

        refusals.CheckEnums(enums, tables);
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

    private static bool HaveOneType(ColumnDefinition one, ColumnDefinition other) =>
        one.ProviderType == other.ProviderType && one.DatabaseType == other.DatabaseType;
}
