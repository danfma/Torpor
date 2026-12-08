namespace Torpor.Sessions.Associations;

/// <summary>The key-owning collection (ADR-0019) a child type belongs to: where its owner's key is stored, and the names its messages use.</summary>
/// <param name="Column">The column of the child's table that holds the owner's key.</param>
/// <param name="Owner">The name of the owner entity.</param>
/// <param name="Collection">The name of the collection field.</param>
internal sealed record OwnerKeyEdge(string Column, string Owner, string Collection);
