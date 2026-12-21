using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// One assigned column of an <see cref="UnnestUpdateStatement"/> together with the optional
/// database type cast required when the array parameter carries text (such as <c>jsonb</c> or a
/// native enum).
/// </summary>
public readonly record struct UnnestUpdateColumn
{
    private UnnestUpdateColumn(ColumnReference column, DatabaseTypeName? databaseType)
    {
        Column = column;
        DatabaseType = databaseType;
    }

    /// <summary>Gets the target column assigned in the <c>SET</c> clause.</summary>
    public ColumnReference Column { get; }

    /// <summary>
    /// Gets the database type to cast the unnested value to, or <see langword="null"/> when no
    /// explicit cast is needed.
    /// </summary>
    public DatabaseTypeName? DatabaseType { get; }

    /// <summary>Creates an assignment target for an <see cref="UnnestUpdateStatement"/>.</summary>
    /// <param name="column">The column assigned to.</param>
    /// <param name="databaseType">Optional database type cast for text-backed columns.</param>
    /// <returns>The column descriptor.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="column"/> is <see langword="null"/>.</exception>
    public static UnnestUpdateColumn Of(
        ColumnReference column,
        DatabaseTypeName? databaseType = null
    )
    {
        ArgumentNullException.ThrowIfNull(column);

        return new UnnestUpdateColumn(column, databaseType);
    }
}
