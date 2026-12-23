namespace Torpor.Sql.Schema;

/// <summary>
/// The join table of a many-to-many collection, which the mappings declare and the script does not
/// create yet (ADR-0035, Slice 4).
/// </summary>
/// <param name="Table">The join table.</param>
/// <param name="Collection">The collection of the owning side.</param>
/// <param name="Owner">The entity that has the collection.</param>
internal sealed record UnscriptedJoinTable(TableName Table, string Collection, string Owner);
