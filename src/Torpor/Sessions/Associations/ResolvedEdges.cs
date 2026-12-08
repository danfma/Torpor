namespace Torpor.Sessions.Associations;

/// <summary>What the factory resolved of the collection edges (ADR-0009, ADR-0019).</summary>
/// <param name="Selections">By owner slot, the selection of each of its collection edges, in declaration order.</param>
/// <param name="OwnerKeys">By child slot, the key-owning collection its type belongs to; <see langword="null"/> for every other type.</param>
internal readonly record struct ResolvedEdges(
    ChildSelection[][] Selections,
    OwnerKeyEdge?[] OwnerKeys
);
