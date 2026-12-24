namespace Torpor.Sql.Syntax;

/// <summary>The columns of a join table that are written from one array each (ADR-0035, Slice 5).</summary>
/// <param name="Table">The join table.</param>
/// <param name="Columns">The key columns, the owner's then the target's, a shared one once.</param>
/// <param name="Casts">
/// For each column, the database type its array of text is cast to, or <see langword="null"/>.
/// </param>
/// <param name="TenantColumn">The tenant column, bound as one scalar after the arrays, if any.</param>
internal sealed record JoinArrayShape(
    TableName Table,
    string[] Columns,
    DatabaseTypeName?[] Casts,
    string? TenantColumn
);
