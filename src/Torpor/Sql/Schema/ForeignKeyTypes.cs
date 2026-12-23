using System.Collections.Generic;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Schema;

/// <summary>
/// The two columns of every pair of every foreign key: the script creates both, and it requires one
/// type of them (ADR-0040, Decision 6).
/// </summary>
internal sealed class ForeignKeyTypes(
    ISchemaDdlDialect dialect,
    ScriptedDefinitions scripted,
    IReadOnlySet<ColumnAddress> columnsOfTwoTypes,
    ICollection<string> problems
)
{
    /// <summary>
    /// Checks the two columns of every pair of every foreign key: the script creates both, and it
    /// requires one type of them.
    /// </summary>
    public void Check(IReadOnlyList<ExpectedTable> tables)
    {
        foreach (var table in tables)
        {
            foreach (var foreignKey in table.ForeignKeys)
            {
                CheckPairs(table.Table, foreignKey);
            }
        }
    }

    private void CheckPairs(TableName table, ExpectedForeignKey foreignKey)
    {
        for (var position = 0; position < foreignKey.Columns.Count; position++)
        {
            var referencing = ColumnAddress.Of(table, foreignKey.Columns[position]);

            var referenced = ColumnAddress.Of(
                foreignKey.Target,
                foreignKey.TargetColumns[position]
            );

            // Both sides are reported, so one run names every column that is missing.
            var isReferencingMissing = ReportIfNotCreated(referencing, foreignKey);
            var isReferencedMissing = ReportIfNotCreated(referenced, foreignKey);

            if (!isReferencingMissing && !isReferencedMissing)
            {
                CheckPairTypes(referencing, referenced, foreignKey);
            }
        }
    }

    private bool ReportIfNotCreated(ColumnAddress column, ExpectedForeignKey foreignKey)
    {
        if (scripted.Creates(column))
        {
            return false;
        }

        problems.Add(
            $"Column '{column.Column}' of table '{column.Table}' is in foreign key '{foreignKey.Name}', and the script does not create it."
        );

        return true;
    }

    private void CheckPairTypes(
        ColumnAddress referencing,
        ColumnAddress referenced,
        ExpectedForeignKey foreignKey
    )
    {
        if (columnsOfTwoTypes.Contains(referencing) || columnsOfTwoTypes.Contains(referenced))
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
            problems.Add(
                $"Column '{referencing.Column}' of table '{referencing.Table}' is '{type.Text}' and column '{referenced.Column}' of table '{referenced.Table}' is '{target.Text}', so foreign key '{foreignKey.Name}' cannot reference it: the script requires one type on both sides."
            );
        }
    }

    private ColumnTypeName? TypeNameOf(ColumnDefinition? definition) =>
        definition is null ? null : ColumnTypeChoice.NameOf(dialect, definition);
}
