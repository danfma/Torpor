using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Enums;

/// <summary>
/// What the enum columns of a catalog need, collected so each native type and each constraint is
/// written once: the nodes are built here and written by the dialect.
/// </summary>
internal sealed class EnumDdlPlan(ISqlDialect dialect)
{
    private readonly Dictionary<DatabaseTypeName, CreateEnumTypeDdl> _types = [];
    private readonly Dictionary<(TableName, string), AddEnumConstraintDdl> _constraints = [];
    private readonly List<string> _conflicts = [];

    /// <summary>Gets the native types two mappings declare differently and the constraints likewise, one message each.</summary>
    public IReadOnlyList<string> Conflicts => _conflicts;

    /// <summary>Gets the native types, in no particular order.</summary>
    public IEnumerable<CreateEnumTypeDdl> Types => _types.Values;

    /// <summary>Gets the check constraints, in no particular order.</summary>
    public IEnumerable<AddEnumConstraintDdl> Constraints => _constraints.Values;

    public void AddType(DatabaseTypeName type, IReadOnlyList<string> labels)
    {
        var ddl = new CreateEnumTypeDdl(type, Render(CreateEnumTypeStatement.Of(type, labels)));

        AddOnce(_types, type, ddl, $"native enum type '{type}'");
    }

    public void AddConstraint(TableName table, string name, EnumCheck check)
    {
        var ddl = new AddEnumConstraintDdl(
            table,
            name,
            Render(AddEnumCheckConstraintStatement.Of(table, name, check))
        );

        AddOnce(_constraints, (table, name), ddl, $"constraint '{name}' of table '{table}'");
    }

    /// <summary>The statements: the native types first, then the constraints, each in a stable order.</summary>
    public IReadOnlyList<EnumDdlStatement> Statements() =>
        [
            .. _types
                .Values.OrderBy(type => type.Type.ToString(), StringComparer.Ordinal)
                .Cast<EnumDdlStatement>(),
            .. _constraints
                .Values.OrderBy(constraint => constraint.Table.Schema ?? "", StringComparer.Ordinal)
                .ThenBy(constraint => constraint.Table.Name, StringComparer.Ordinal)
                .ThenBy(constraint => constraint.ConstraintName, StringComparer.Ordinal)
                .Cast<EnumDdlStatement>(),
        ];

    private string Render(SqlStatement statement)
    {
        var writer = new SqlTextWriter(dialect, PlaceholderStyle.Positional);

        statement.Accept(writer);

        return writer.ToString();
    }

    private void AddOnce<TKey, TStatement>(
        Dictionary<TKey, TStatement> statements,
        TKey key,
        TStatement statement,
        string description
    )
        where TKey : notnull
        where TStatement : EnumDdlStatement
    {
        if (!statements.TryAdd(key, statement) && statements[key].Sql != statement.Sql)
        {
            _conflicts.Add(
                $"Two mappings declare the {description} differently: '{statements[key].Sql}' and '{statement.Sql}'."
            );
        }
    }
}
