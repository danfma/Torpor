using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Mapping;

namespace Torpor.Sessions.Associations;

/// <summary>
/// Resolves the collection edges of the registered models against each other (ADR-0009, Decision 6):
/// every edge must name a registered child that has the foreign key column the edge loads by, and
/// that column must be the one of the child's many-to-one reference back to the owner, which writes
/// the key; no two collections of one owner may name the same back-reference. A key-owning edge
/// (ADR-0019) names a column that is not a column of the child, no other key-owning edge may name the
/// same child, and the child holds no many-to-one reference to the owner. The generator checks the
/// same rules at build time (TORP0033, TORP0035, TORP0037, TORP0006, TORP0026, TORP0063); this is the
/// guard for a catalog built by hand or from another version.
/// </summary>
internal static class CollectionEdges
{
    /// <summary>Resolves the edges of the registered models, by slot index; a slot without collections has none.</summary>
    /// <param name="models">The registered models by slot index.</param>
    /// <returns>For each slot, the selection of each of its collection edges, in declaration order, and the key-owning collection (ADR-0019) its type is the child of, if any.</returns>
    /// <exception cref="InvalidOperationException">An edge names an unregistered child, a column the child lacks, or a child that does not reference the owner.</exception>
    public static ResolvedEdges Of(ReadOnlySpan<EntityModel?> models)
    {
        var byType = new Dictionary<Type, EntityModel>();
        var ownerKeys = new Dictionary<Type, OwnerKeyEdge>();

        foreach (var model in models)
        {
            if (model is not null)
            {
                byType[model.EntityType] = model;
            }
        }

        VerifyKeyOwningChildren(models);

        var selections = new ChildSelection[models.Length][];

        for (var index = 0; index < models.Length; index++)
        {
            selections[index] = models[index] is { } owner ? Resolve(owner, byType, ownerKeys) : [];
        }

        var byChild = new OwnerKeyEdge?[models.Length];

        for (var index = 0; index < models.Length; index++)
        {
            if (models[index] is { } model && ownerKeys.TryGetValue(model.EntityType, out var key))
            {
                byChild[index] = key;
            }
        }

        return new ResolvedEdges(selections, byChild);
    }

    /// <summary>A child is the child of one key-owning edge at most: it would need two key columns, each NOT NULL for a child that belongs to one of its owners.</summary>
    private static void VerifyKeyOwningChildren(ReadOnlySpan<EntityModel?> models)
    {
        var owners = new Dictionary<Type, (EntityModel Owner, OneToManyEdge Edge)>();

        foreach (var owner in models)
        {
            if (owner is null)
            {
                continue;
            }

            foreach (var edge in owner.Associations.OneToMany)
            {
                if (!edge.OwnsKey)
                {
                    continue;
                }

                if (!owners.TryAdd(edge.Child, (owner, edge)))
                {
                    var first = owners[edge.Child];

                    throw Fail(
                        owner,
                        edge,
                        $"'{first.Owner.EntityName}' already owns the key of '{edge.Child.Name}' through its collection '{first.Edge.Collection}', and a child has one key-owning collection"
                    );
                }
            }
        }
    }

    private static ChildSelection[] Resolve(
        EntityModel owner,
        Dictionary<Type, EntityModel> byType,
        Dictionary<Type, OwnerKeyEdge> ownerKeys
    )
    {
        var edges = owner.Associations.OneToMany;
        var selections = new ChildSelection[edges.Length];
        var backReferences = new Dictionary<(Type Child, string Column), string>();

        for (var index = 0; index < edges.Length; index++)
        {
            var edge = edges[index];

            var child = byType.TryGetValue(edge.Child, out var found)
                ? found
                : throw Fail(
                    owner,
                    edge,
                    $"'{edge.Child.FullName}' has no mapping in this session factory. Register its mapping too"
                );

            if (edge.OwnsKey)
            {
                selections[index] = KeyOwningSelection(owner, edge, child, ownerKeys);
                RequireNewBackReference(backReferences, owner, edge, child);

                continue;
            }

            if (!child.Shape.Columns.Contains(edge.ForeignKeyColumn))
            {
                throw Fail(
                    owner,
                    edge,
                    $"'{child.EntityName}' has no column '{edge.ForeignKeyColumn}'"
                );
            }

            var referenceColumns = ReferenceColumns(child, owner.EntityType);

            if (!referenceColumns.Contains(edge.ForeignKeyColumn))
            {
                throw Fail(
                    owner,
                    edge,
                    referenceColumns.Length == 0
                        ? $"'{child.EntityName}' has no many-to-one reference to '{owner.EntityName}' to write the key"
                        : $"'{child.EntityName}' references '{owner.EntityName}' by {Quoted(referenceColumns)}, not by '{edge.ForeignKeyColumn}', so no reference writes the key the collection loads by"
                );
            }

            RequireNewBackReference(backReferences, owner, edge, child);

            selections[index] = new ChildSelection(child.Shape, edge.ForeignKeyColumn);
        }

        return selections;
    }

    private static void RequireNewBackReference(
        Dictionary<(Type Child, string Column), string> backReferences,
        EntityModel owner,
        OneToManyEdge edge,
        EntityModel child
    )
    {
        if (!backReferences.TryAdd((edge.Child, edge.ForeignKeyColumn), edge.Collection))
        {
            throw Fail(
                owner,
                edge,
                $"the collection '{backReferences[(edge.Child, edge.ForeignKeyColumn)]}' already loads '{child.EntityName}' by the column '{edge.ForeignKeyColumn}', so both would hold the same rows"
            );
        }
    }

    /// <summary>The selection of a key-owning edge: the child's shape with the key column, which is no column of the child and which no reference of the child to the owner may write too.</summary>
    private static ChildSelection KeyOwningSelection(
        EntityModel owner,
        OneToManyEdge edge,
        EntityModel child,
        Dictionary<Type, OwnerKeyEdge> ownerKeys
    )
    {
        RequireOwningCascade(owner, edge);

        // Ignoring case, unlike the neighbouring comparisons: a key that differs from a column only in
        // case is TORP0026's, because query results are matched ignoring case.
        for (var ordinal = 0; ordinal < child.Shape.ColumnCount; ordinal++)
        {
            if (
                string.Equals(
                    child.Shape.ColumnAt(ordinal),
                    edge.ForeignKeyColumn,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                throw Fail(
                    owner,
                    edge,
                    $"its key column '{edge.ForeignKeyColumn}' is a column of '{child.EntityName}' already ('{child.Shape.ColumnAt(ordinal)}'); a key-owning collection's key is not a member of its child"
                );
            }
        }

        if (ReferenceColumns(child, owner.EntityType).Length > 0)
        {
            throw Fail(
                owner,
                edge,
                $"'{child.EntityName}' also references '{owner.EntityName}' with a many-to-one, so two members would say who the parent is; use .Inverse for that model"
            );
        }

        var key = new OwnerKeyEdge(
            edge.ForeignKeyColumn,
            owner.EntityName,
            edge.Collection,
            child.Shape.WithOwnerKey(edge.ForeignKeyColumn)
        );

        ownerKeys[edge.Child] = key;

        return new ChildSelection(key.Shape, edge.ForeignKeyColumn);
    }

    /// <summary>A key-owning collection inserts its new children and deletes the removed ones: any other cascade would leave rows out of step with memory (TORP0062).</summary>
    private static void RequireOwningCascade(EntityModel owner, OneToManyEdge edge)
    {
        if (edge.Cascade != (Cascade.All | Cascade.DeleteOrphans))
        {
            throw Fail(
                owner,
                edge,
                $"it owns its key, so it must cascade Cascade.All | Cascade.DeleteOrphans, not {edge.Cascade}"
            );
        }
    }

    private static string[] ReferenceColumns(EntityModel child, Type target)
    {
        var columns = new List<string>();

        foreach (var edge in child.Associations.ManyToOne)
        {
            if (edge.Target == target)
            {
                columns.Add(edge.Column);
            }
        }

        return [.. columns];
    }

    private static string Quoted(string[] columns) =>
        string.Join(", ", columns.Select(column => $"'{column}'"));

    private static InvalidOperationException Fail(
        EntityModel owner,
        OneToManyEdge edge,
        string reason
    ) =>
        new($"The collection '{edge.Collection}' of '{owner.EntityName}' is not usable: {reason}.");
}
