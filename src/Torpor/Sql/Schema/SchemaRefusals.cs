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
    private readonly ScriptedNames _names;
    private readonly ScriptedTypes _types;
    private readonly SharedTableAgreement _agreement;

    private SchemaRefusals(ISchemaDdlDialect dialect, EnumDdlPlan enums)
    {
        _dialect = dialect;
        _names = new ScriptedNames(dialect);
        _types = new ScriptedTypes(dialect, enums, _names, _problems);
        _agreement = new SharedTableAgreement(dialect, _problems);
    }

    private void CheckTable(ExpectedTable table)
    {
        CheckNames(table);
        CheckColumns(table);
        _agreement.Check(table);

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
            _names.Schema(schema);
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

    private void CheckColumns(ExpectedTable table)
    {
        foreach (var declared in ScriptedColumns.Of(table))
        {
            _names.Mapped(declared.Column.Name, $"column of table '{table.Table}'");
            _types.Check(table, declared);
        }
    }

    private void CheckAcrossTables(
        IReadOnlyList<ExpectedTable> tables,
        EnumDdlPlan enums,
        IReadOnlyList<EnumColumnDefinition> enumColumns
    )
    {
        var scripted = ScriptedDefinitions.Of(tables);
        var keys = new ForeignKeyTypes(_dialect, scripted, _agreement.ColumnsOfTwoTypes, _problems);
        var enumRefusals = new EnumColumnRefusals(_dialect, scripted, _names, _problems);

        keys.Check(tables);
        enumRefusals.CheckColumns(enumColumns);
        enumRefusals.CheckTypes(enums);
        _problems.UnionWith(_names.Problems());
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
            refusals.CheckTable(table);
        }

        refusals.CheckAcrossTables(tables, enums, enumColumns);
        refusals.CheckJoinTables(joinTables);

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
}
