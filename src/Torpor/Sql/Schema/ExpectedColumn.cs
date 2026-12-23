namespace Torpor.Sql.Schema;

/// <summary>A column the mappings expect.</summary>
/// <param name="Name">The column, unquoted.</param>
/// <param name="Definition">What the mapping says about it; <see langword="null"/> when the persistence describes no column (it is then compared by name only).</param>
/// <param name="ComparesNullability">Whether its nullability is compared: not for the owner key of a key-owning collection, which no member holds.</param>
/// <param name="IsGenerated">
/// Whether the database has the column by itself (a generated version, <c>xmin</c>), so no script
/// creates it.
/// </param>
/// <param name="OnlyWriter">
/// Who writes the column, when only some rows of the table do: the others are inserted without it, so
/// it has to be nullable or have a default. <see langword="null"/> for a column every insert writes.
/// </param>
internal sealed record ExpectedColumn(
    string Name,
    ColumnDefinition? Definition,
    bool ComparesNullability,
    bool IsGenerated = false,
    string? OnlyWriter = null
);
