using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A context with the part of the mapped model it depends on, and nothing more: the entities it
/// lists, and which of the types its queries return rows of are mapped entities
/// (<see cref="MappedRows"/>). An edit of an entity the context does not list leaves this value
/// equal, so nothing of the context is emitted again (ADR-0023, Decision 14).
/// </summary>
internal sealed record ContextSelection(
    ContextDeclaration Declaration,
    EquatableArray<SelectedAggregate> Aggregates,
    EquatableArray<string> MappedRows
)
{
    public static ContextSelection Of(
        ContextDeclaration declaration,
        EquatableArray<KnownEntity> known
    )
    {
        var byIdentity = new Dictionary<string, KnownEntity>();

        foreach (var entity in known)
        {
            byIdentity[entity.Identity] = entity;
        }

        var aggregates = declaration.Aggregates.Select(aggregate =>
            AggregateOf(
                aggregate,
                declaration.Parts.FirstOrDefault(part => part.Name == aggregate.RepositoryName),
                byIdentity,
                known
            )
        );

        var mappedRows = declaration
            .Parts.SelectMany(part => part.Methods)
            .Select(method => method.Return.RowIdentity)
            .OfType<string>()
            .Where(byIdentity.ContainsKey)
            .Distinct()
            .OrderBy(identity => identity, StringComparer.Ordinal);

        return new ContextSelection(
            declaration,
            EquatableArray.From(aggregates),
            EquatableArray.From(mappedRows)
        );
    }

    /// <summary>An aggregate with its entity as the mappings know it, and the collection that owns that entity.</summary>
    private static SelectedAggregate AggregateOf(
        AggregateDeclaration aggregate,
        RepositoryPart? part,
        Dictionary<string, KnownEntity> byIdentity,
        EquatableArray<KnownEntity> known
    )
    {
        if (!byIdentity.TryGetValue(aggregate.EntityIdentity, out var entity))
        {
            return SelectedAggregate.Unmapped(aggregate, part);
        }

        var owner = known
            .Select(candidate => candidate.Entity)
            .OfType<ContextEntity>()
            .SelectMany(candidate =>
                candidate
                    .Collections.Where(collection =>
                        collection.Ownership != ChildOwnership.None
                        && collection.ChildIdentity == aggregate.EntityIdentity
                    )
                    .Select(collection => new ChildOwner(
                        candidate.Name,
                        collection.Name,
                        collection.Ownership
                    ))
            )
            .OrderByDescending(owner => owner.Ownership)
            .ThenBy(owner => owner.OwnerEntity, StringComparer.Ordinal)
            .ThenBy(owner => owner.Collection, StringComparer.Ordinal)
            .FirstOrDefault();

        return new SelectedAggregate(aggregate, true, entity.Entity, owner, part);
    }
}
