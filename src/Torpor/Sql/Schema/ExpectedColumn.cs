namespace Torpor.Sql.Schema;

/// <summary>A column the mappings expect.</summary>
/// <param name="Name">The column, unquoted.</param>
/// <param name="Definition">What the mapping says about it, when the persistence describes it.</param>
/// <param name="ComparesNullability">Whether validation compares nullability.</param>
/// <param name="IsGenerated">
/// Whether the database has the column by itself (a generated version, <c>xmin</c>), so no script
/// creates it.
/// </param>
internal sealed record ExpectedColumn(
    string Name,
    ColumnDefinition? Definition,
    bool ComparesNullability,
    bool IsGenerated = false
);
