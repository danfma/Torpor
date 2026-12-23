using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Sql.Schema;

/// <summary>
/// The columns a script creates for a table, in the order of ADR-0040, Decision 7: what the entities
/// map, taken in ordinal order of their names, each in its mapping order; then what key-owning
/// collections add, by owner; an element or join table keeps its own order. A column the database has by
/// itself is left out. The order never depends on which entity type was used first.
/// </summary>
internal static class ScriptedColumns
{
    public static IReadOnlyList<DeclaredColumn> Of(ExpectedTable table) =>
        [
            .. Created(table)
                .GroupBy(declared => declared.Column.Name, StringComparer.Ordinal)
                .Select(DefinitionOf),
        ];

    /// <summary>
    /// Every declaration of a column the script creates, in the order of <see cref="InOrder"/>: a
    /// column that any entity says the database generates is left out.
    /// </summary>
    public static IEnumerable<DeclaredColumn> Created(ExpectedTable table)
    {
        var generated = table
            .Declarations.Where(declared => declared.Column.IsGenerated)
            .Select(declared => declared.Column.Name)
            .ToHashSet(StringComparer.Ordinal);

        return InOrder(table).Where(declared => !generated.Contains(declared.Column.Name));
    }

    /// <summary>Every declaration of the table, in the order columns are taken from it.</summary>
    public static IEnumerable<DeclaredColumn> InOrder(ExpectedTable table) =>
        // Both sorts are stable: the columns of one entity stay in the order it declared them.
        table
            .Declarations.OrderBy(declared => declared.Origin)
            .ThenBy(declared => declared.Entity, StringComparer.Ordinal);

    /// <summary>
    /// The declaration a column is created from: the first one, except that of the collection keys
    /// alone, the key of a collection of a subtype wins, whose nullable column every row accepts.
    /// </summary>
    private static DeclaredColumn DefinitionOf(IEnumerable<DeclaredColumn> declarations)
    {
        var first = declarations.First();

        return first.Origin == ColumnOrigin.Mapped
            ? first
            : declarations.FirstOrDefault(declared => declared.Column.OnlyWriter is not null)
                ?? first;
    }
}
