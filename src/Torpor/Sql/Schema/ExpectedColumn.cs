namespace Torpor.Sql.Schema;

/// <summary>A column the mappings read or write, as the comparison expects it (ADR-0029).</summary>
/// <param name="Name">The column, unquoted.</param>
/// <param name="Definition">What the mapping says about it; <see langword="null"/> when the persistence describes no column (it is then compared by name only).</param>
/// <param name="ComparesNullability">Whether its nullability is compared: not for the owner key of a key-owning collection, which no member holds.</param>
internal sealed record ExpectedColumn(
    string Name,
    ColumnDefinition? Definition,
    bool ComparesNullability
);
