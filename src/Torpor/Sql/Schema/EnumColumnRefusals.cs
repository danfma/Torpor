using System.Collections.Generic;
using Torpor.Sql.Enums;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Schema;

/// <summary>
/// The enum columns, types and check constraints of a script (ADR-0021, ADR-0040 Decision 6): each
/// is on a column the script creates, and each type has a name the database leaves free.
/// </summary>
internal sealed class EnumColumnRefusals(
    ISchemaDdlDialect dialect,
    ScriptedDefinitions scripted,
    ScriptedNames names,
    ICollection<string> problems
)
{
    public void CheckColumns(IReadOnlyList<EnumColumnDefinition> columns)
    {
        foreach (var column in columns)
        {
            if (!scripted.HasTable(column.Table))
            {
                problems.Add(
                    $"The enum column '{column.Column}' is on table '{column.Table}', which no mapping uses."
                );
            }
            else if (!scripted.Creates(ColumnAddress.Of(column.Table, column.Column)))
            {
                problems.Add(
                    $"The enum column '{column.Column}' of table '{column.Table}' is a column that the script does not create."
                );
            }
        }
    }

    public void CheckTypes(EnumDdlPlan enums)
    {
        foreach (var conflict in enums.Conflicts)
        {
            problems.Add(conflict);
        }

        foreach (var type in enums.Types)
        {
            var description = $"enum type '{type.Type}'";

            names.Type(type.Type.Schema, type.Type.Name, description);
            names.Mapped(type.Type.Name, $"type '{type.Type}'");

            if (type.Type.Schema is { } schema)
            {
                names.Schema(schema);
            }
            else if (dialect.IsCatalogTypeName(type.Type.Name))
            {
                problems.Add(
                    $"The {description} has no schema and has the name of a type of the database's catalog, which its columns would get: name it with its schema, as in 'public.{type.Type.Name}'."
                );
            }
        }

        foreach (var check in enums.Constraints)
        {
            var description = $"check of table '{check.Table}'";

            names.Constraint(check.Table, check.ConstraintName, description);
            names.Mapped(check.ConstraintName, description);
        }
    }
}
