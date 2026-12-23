using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Schema;

/// <summary>
/// What the entities of one table say differently (ADR-0040, Decision 6): a column's type or
/// nullability, the primary key, and the discriminator of a class hierarchy.
/// </summary>
internal sealed class SharedTableAgreement(ISchemaDdlDialect dialect, ICollection<string> problems)
{
    private readonly HashSet<ColumnAddress> _twoTypes = [];

    /// <summary>
    /// Gets the columns reported for having two types, which their foreign keys do not repeat.
    /// </summary>
    public IReadOnlySet<ColumnAddress> ColumnsOfTwoTypes => _twoTypes;

    public void Check(ExpectedTable table)
    {
        CheckColumns(table);
        CheckKey(table);
        CheckDiscriminators(table);
    }

    /// <summary>
    /// The discriminator of a hierarchy is required and has no default, so an entity of the table
    /// that does not map it could not insert a row.
    /// </summary>
    private void CheckDiscriminators(ExpectedTable table)
    {
        var entities = table
            .Declarations.Where(declared => declared.Origin == ColumnOrigin.Mapped)
            .GroupBy(declared => declared.Entity, declared => declared.Column.Name);

        foreach (var entity in entities)
        {
            foreach (var column in table.Discriminators.Except(entity, StringComparer.Ordinal))
            {
                problems.Add(
                    $"Entity '{entity.Key}' maps table '{table.Table}' of a class hierarchy and not its discriminator column '{column}', so it cannot insert a row. Map that column in the entity."
                );
            }
        }
    }

    /// <summary>What the entities of a table say about their columns, the shared ones included.</summary>
    private void CheckColumns(ExpectedTable table)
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
            problems.Add(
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
                problems.Add(
                    $"Entities '{kept.Entity}' and '{declared.Entity}' map table '{table.Table}' and disagree about column '{declared.Column.Name}'."
                );
            }
        }
    }

    /// <summary>
    /// A column a collection or an element table adds takes its definition from the owner, so it is
    /// reported when it has another type than the column of that name: a foreign key over it would
    /// not be accepted. Its nullability is compared only for the key of a collection of a subtype,
    /// which the other rows of the hierarchy are inserted without.
    /// </summary>
    private void CheckAdded(
        ExpectedTable table,
        Dictionary<string, DeclaredColumn> first,
        DeclaredColumn added
    )
    {
        if (added.Column.Definition is not { } definition || first.TryAdd(added.Column.Name, added))
        {
            return;
        }

        var kept = first[added.Column.Name];

        if (!HaveOneType(kept.Column.Definition!, definition))
        {
            _twoTypes.Add(ColumnAddress.Of(table.Table, added.Column.Name));

            problems.Add(
                $"Column '{added.Column.Name}' of table '{table.Table}' has one type for '{kept.Entity}' and another for the key of a collection of '{added.Entity}'."
            );
        }

        if (
            added.Column.OnlyWriter is { } writer
            && kept.Origin == ColumnOrigin.Mapped
            && !kept.Column.Definition!.IsNullable
        )
        {
            problems.Add(
                $"Column '{added.Column.Name}' of table '{table.Table}' is NOT NULL as '{kept.Entity}' maps it, but in the class hierarchy only {writer} write it, so the insert of any other row would fail. Make that member nullable, or give the collection another key column."
            );
        }
    }

    private void CheckKey(ExpectedTable table)
    {
        var keys = table.DeclaredKeys.OrderBy(key => key.Entity, StringComparer.Ordinal).ToList();

        foreach (var other in keys.Skip(1).Where(key => !key.Columns.Equals(keys[0].Columns)))
        {
            problems.Add(
                $"Entities '{keys[0].Entity}' and '{other.Entity}' map table '{table.Table}' and disagree about its primary key."
            );
        }
    }

    private bool HaveOneType(ColumnDefinition one, ColumnDefinition other)
    {
        var type = ColumnTypeChoice.NameOf(dialect, one);

        // Two provider types without a default type are not one type for that.
        return type == ColumnTypeChoice.NameOf(dialect, other)
            && (type is not null || one.ProviderType == other.ProviderType);
    }
}
