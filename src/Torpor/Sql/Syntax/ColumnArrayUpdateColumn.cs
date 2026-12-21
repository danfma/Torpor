using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// One assigned or key column of a <see cref="ColumnArrayUpdateStatement"/> together with the
/// optional database type cast required when the array parameter carries text (such as <c>jsonb</c>
/// or a native enum).
/// </summary>
public readonly record struct ColumnArrayUpdateColumn
{
    private ColumnArrayUpdateColumn(ColumnReference column, DatabaseTypeName? databaseType)
    {
        Column = column;
        DatabaseType = databaseType;
    }

    /// <summary>Gets the target or key column.</summary>
    public ColumnReference Column { get; }

    /// <summary>
    /// Gets the database type to cast the array element value to, or <see langword="null"/> when
    /// no explicit cast is needed.
    /// </summary>
    public DatabaseTypeName? DatabaseType { get; }

    /// <summary>Creates a column descriptor for a <see cref="ColumnArrayUpdateStatement"/>.</summary>
    /// <param name="column">The column.</param>
    /// <param name="databaseType">Optional database type cast for text-backed columns.</param>
    /// <returns>The column descriptor.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="column"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="databaseType"/> is <c>default(DatabaseTypeName)</c>.</exception>
    public static ColumnArrayUpdateColumn Of(
        ColumnReference column,
        DatabaseTypeName? databaseType = null
    )
    {
        ArgumentNullException.ThrowIfNull(column);

        if (databaseType is { Name: null })
        {
            throw new ArgumentException(
                "A column database type cast cannot be default(DatabaseTypeName).",
                nameof(databaseType)
            );
        }

        return new ColumnArrayUpdateColumn(column, databaseType);
    }
}
