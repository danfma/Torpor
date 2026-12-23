using System.Collections.Generic;
using System.Linq;
using Torpor.Sql.Enums;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Schema;

/// <summary>
/// The type of each column a script creates (ADR-0040, Decision 3): it has a default, or it is one
/// the script creates or the database has built in.
/// </summary>
internal sealed class ScriptedTypes(
    ISchemaDdlDialect dialect,
    EnumDdlPlan enums,
    ScriptedNames names,
    ICollection<string> problems
)
{
    private readonly HashSet<DatabaseTypeName> _created =
    [
        .. enums.Types.Select(type => type.Type),
    ];

    public void Check(ExpectedTable table, DeclaredColumn declared)
    {
        if (declared.Column.Definition is not { } definition)
        {
            return;
        }

        if (definition.DatabaseType is { } type)
        {
            names.Mapped(type.Name, $"type '{type}'");

            if (type.Schema is { } schema)
            {
                names.Mapped(schema, $"schema '{schema}'");
            }

            if (!_created.Contains(type) && !dialect.IsBuiltInType(type))
            {
                problems.Add(
                    $"Column '{declared.Column.Name}' of table '{table.Table}' has the database type '{type}'. The script creates only the types that the mappings register, and one other type refuses the whole script: generate it from a factory without the mapping that declares '{declared.Entity}' and the mappings that reference it, and write their tables by hand."
                );
            }
        }
        else if (ColumnTypeChoice.For(dialect, definition) is null)
        {
            problems.Add(
                $"Column '{declared.Column.Name}' of table '{table.Table}' ('{declared.Entity}') stores '{definition.ProviderType}', which has no default database type."
            );
        }
    }
}
