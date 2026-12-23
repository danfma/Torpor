using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// A context with the part of the mapped model it depends on, and nothing more: the entities it
/// lists; which of the types its queries return rows of or take are mapped entities
/// (<see cref="MappedRows"/>, among them those no row can be of, <see cref="RowlessRows"/>), which are stored by a column (<see cref="StoredTypes"/>) and which
/// are components (<see cref="Components"/>), and which of the entities they return rows of have no
/// version (<see cref="UnversionedRows"/>); and, when a query names entities in its text, those
/// entities (<see cref="Referenced"/>) and the names of every mapped entity, for the message that
/// lists them (<see cref="MappedEntities"/>). An edit of an entity the context does not use leaves
/// this value equal, so nothing of the context is emitted again (ADR-0023, Decision 14).
/// </summary>
internal sealed record ContextSelection(
    ContextDeclaration Declaration,
    EquatableArray<SelectedAggregate> Aggregates,
    EquatableArray<string> MappedRows,
    EquatableArray<ContextEntity> Referenced,
    EquatableArray<MappedEntityName> MappedEntities,
    EquatableArray<string> StoredTypes,
    EquatableArray<string> Components,
    EquatableArray<string> UnversionedRows,
    EquatableArray<string> RowlessRows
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
            AggregateOf(aggregate, byIdentity, known)
        );

        var methods = declaration.Parts.SelectMany(part => part.Methods).ToList();

        var mappedRows = methods
            .SelectMany(method =>
                method
                    .Parameters.Select(parameter => parameter.TypeIdentity)
                    .Append(method.Return.RowIdentity)
            )
            .OfType<string>()
            .Where(byIdentity.ContainsKey)
            .Distinct()
            .OrderBy(identity => identity, StringComparer.Ordinal);

        var rowless = mappedRows.Where(identity => byIdentity[identity].HasNoRows);

        var names = methods.SelectMany(method => method.Source.EntityNames).Distinct().ToList();

        var referenced = known
            .Select(entity => entity.Entity)
            .OfType<ContextEntity>()
            .Where(entity => names.Contains(entity.Name) || names.Contains(entity.Identity))
            .OrderBy(entity => entity.Identity, StringComparer.Ordinal);

        IEnumerable<MappedEntityName> mappedEntities =
            names.Count == 0
                ? []
                : known
                    .Select(entity => entity.Entity)
                    .OfType<ContextEntity>()
                    .Select(entity => new MappedEntityName(entity.Name, entity.Identity))
                    .OrderBy(entity => entity.Identity, StringComparer.Ordinal);

        var entities = known.Select(entity => entity.Entity).OfType<ContextEntity>().ToList();

        var storedTypes = methods
            .Select(method => method.Return.RowType)
            .OfType<string>()
            .Where(row =>
                entities.Any(entity => entity.Columns.Any(column => column.ComparedType == row))
            )
            .Distinct()
            .OrderBy(type => type, StringComparer.Ordinal);

        var components = methods
            .SelectMany(method =>
                method.Parameters.Select(parameter => parameter.Type.TrimEnd('?'))
            )
            .Where(type => entities.Any(entity => entity.Components.Contains(type)))
            .Distinct()
            .OrderBy(type => type, StringComparer.Ordinal);

        var unversioned = methods
            .Select(method => method.Return.RowIdentity)
            .OfType<string>()
            .Where(identity =>
                byIdentity.TryGetValue(identity, out var row)
                && row.Entity is { IsVersioned: false }
            )
            .Distinct()
            .OrderBy(identity => identity, StringComparer.Ordinal);

        return new ContextSelection(
            declaration,
            EquatableArray.From(aggregates),
            EquatableArray.From(mappedRows),
            EquatableArray.From(referenced),
            EquatableArray.From(mappedEntities),
            EquatableArray.From(storedTypes),
            EquatableArray.From(components),
            EquatableArray.From(unversioned),
            EquatableArray.From(rowless)
        );
    }

    /// <summary>The <c>[Aggregate]</c> declaration of one of the context's entities.</summary>
    public AggregateDeclaration DeclarationOf(ContextEntity entity) =>
        Declaration.Aggregates.First(aggregate => aggregate.EntityIdentity == entity.Identity);

    /// <summary>An aggregate with its entity as the mappings know it, and the collection that owns that entity.</summary>
    private static SelectedAggregate AggregateOf(
        AggregateDeclaration aggregate,
        Dictionary<string, KnownEntity> byIdentity,
        EquatableArray<KnownEntity> known
    )
    {
        if (!byIdentity.TryGetValue(aggregate.EntityIdentity, out var entity))
        {
            return SelectedAggregate.Unmapped(aggregate);
        }

        if (entity.HasNoRows)
        {
            return SelectedAggregate.WithoutRows(aggregate);
        }

        var owner = OwnerOf(aggregate.EntityIdentity, entity.Entity, known);

        return new SelectedAggregate(aggregate, true, entity.Entity, owner);
    }

    /// <summary>
    /// The collection that owns the most of the entity of <paramref name="identity"/>: one whose
    /// child is it or a class <paramref name="child"/> derives from in its hierarchy, so a
    /// subtree's collection leaves its siblings alone (ADR-0034, Slice 7).
    /// </summary>
    private static ChildOwner? OwnerOf(
        string identity,
        ContextEntity? child,
        EquatableArray<KnownEntity> known
    ) =>
        known
            .Select(candidate => candidate.Owner)
            .OfType<CollectionOwner>()
            .SelectMany(candidate =>
                candidate
                    .Collections.Where(collection =>
                        collection.Ownership != ChildOwnership.None
                        && (
                            collection.ChildIdentity == identity
                            || child?.DerivesFrom(collection.ChildIdentity) == true
                        )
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
}
