using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Mapping;
using Torpor.Sql;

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
    /// <param name="roots">The hierarchies; a subtype's rows and references are its root's (ADR-0034, §4.2).</param>
    /// <returns>For each slot, the selection of each of its collection edges, in declaration order, and the key-owning collection (ADR-0019) its type is the child of, if any.</returns>
    /// <exception cref="InvalidOperationException">An edge names an unregistered child, a column the child lacks, or a child that does not reference the owner.</exception>
    public static ResolvedEdges Of(ReadOnlySpan<EntityModel?> models, HierarchyRoots roots)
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

        VerifyKeyOwningChildren(models, roots);

        var selections = new ChildSelection[models.Length][];

        for (var index = 0; index < models.Length; index++)
        {
            selections[index] = models[index] is { } owner
                ? Resolve(owner, byType, ownerKeys, roots)
                : [];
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
    private static void VerifyKeyOwningChildren(
        ReadOnlySpan<EntityModel?> models,
        HierarchyRoots roots
    )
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

                var rows = roots.RootOf(edge.Child);

                if (!owners.TryAdd(rows, (owner, edge)))
                {
                    var first = owners[rows];

                    throw Fail(
                        owner,
                        edge,
                        $"'{first.Owner.EntityName}' already owns the key of '{first.Edge.Child.Name}' through its collection '{first.Edge.Collection}', and a child, or a hierarchy, has one key-owning collection"
                    );
                }
            }
        }
    }

    private static ChildSelection[] Resolve(
        EntityModel owner,
        Dictionary<Type, EntityModel> byType,
        Dictionary<Type, OwnerKeyEdge> ownerKeys,
        HierarchyRoots roots
    )
    {
        var edges = owner.Associations.OneToMany;
        var selections = new ChildSelection[edges.Length];
        var backReferences = new List<BackReferenceClaim>();

        for (var index = 0; index < edges.Length; index++)
        {
            var edge = edges[index];

            var child = byType.TryGetValue(roots.RootOf(edge.Child), out var found)
                ? found
                : throw Fail(
                    owner,
                    edge,
                    $"'{edge.Child.FullName}' has no mapping in this session factory. Register its mapping too"
                );

            var filter = FilterOf(owner, edge, roots);

            if (edge.OwnsKey)
            {
                selections[index] = KeyOwningSelection(owner, edge, child, ownerKeys, roots) with
                {
                    Filter = filter,
                };

                RequireNewBackReference(backReferences, owner, edge, child);

                continue;
            }

            foreach (var column in edge.ForeignKey.Names)
            {
                if (!child.Shape.Columns.Contains(column))
                {
                    throw Fail(owner, edge, $"'{child.EntityName}' has no column '{column}'");
                }
            }

            var referenceColumns = WritingReferenceColumns(child, owner, edge, roots);

            if (!referenceColumns.Contains(edge.ForeignKey))
            {
                throw Fail(
                    owner,
                    edge,
                    referenceColumns.Count == 0
                        ? $"'{child.EntityName}' has no many-to-one reference to '{owner.EntityName}' to write the key"
                        : $"'{child.EntityName}' references '{owner.EntityName}' by {Quoted(referenceColumns)}, not by {edge.ForeignKey}, so no reference writes the key the collection loads by"
                );
            }

            RequireNewBackReference(backReferences, owner, edge, child);

            selections[index] = new ChildSelection(child.Shape, edge.ForeignKey, filter);
        }

        return selections;
    }

    // Two collections hold the same rows only when one member type includes the other: sibling
    // subtypes of a table-per-hierarchy are told apart by their discriminator (ADR-0034, §4.2).
    private static void RequireNewBackReference(
        List<BackReferenceClaim> backReferences,
        EntityModel owner,
        OneToManyEdge edge,
        EntityModel child
    )
    {
        foreach (var claim in backReferences)
        {
            if (
                claim.Key.Equals(edge.ForeignKey)
                && (
                    claim.Child.IsAssignableTo(edge.Child) || edge.Child.IsAssignableTo(claim.Child)
                )
            )
            {
                throw Fail(
                    owner,
                    edge,
                    $"the collection '{claim.Collection}' already loads '{child.EntityName}' by the column(s) {edge.ForeignKey}, so both would hold the same rows"
                );
            }
        }

        backReferences.Add(new BackReferenceClaim(edge.Child, edge.ForeignKey, edge.Collection));
    }

    /// <summary>The selection of a key-owning edge: the child's shape with the key column, which is no column of the child and which no reference of the child to the owner may write too.</summary>
    private static ChildSelection KeyOwningSelection(
        EntityModel owner,
        OneToManyEdge edge,
        EntityModel child,
        Dictionary<Type, OwnerKeyEdge> ownerKeys,
        HierarchyRoots roots
    )
    {
        RequireOwningCascade(owner, edge);

        // One column per leaf of the owner's key, in order: the owner key pairs them by position
        // (ADR-0026; schema validation, ADR-0029, compares each with its leaf). The generator
        // refuses it at build time (TORP0112); this is the guard of a hand-built catalog.
        if (edge.ForeignKey.Count != owner.Shape.KeyOrdinals.Length)
        {
            throw Fail(
                owner,
                edge,
                $"its key names {edge.ForeignKey.Count} column(s) {edge.ForeignKey}, but '{owner.EntityName}' has {owner.Shape.KeyOrdinals.Length} key column(s); a key-owning collection names one column per leaf of its owner's key, in order"
            );
        }

        var (owned, shared) = OwnedKeyColumns(owner, edge, child);

        if (ReferencesOwner(child, owner, edge, roots))
        {
            throw Fail(
                owner,
                edge,
                $"'{child.EntityName}' also references '{owner.EntityName}' with a many-to-one, so two members would say who the parent is; use .Inverse for that model"
            );
        }

        var key = new OwnerKeyEdge(
            edge.ForeignKey,
            owner.EntityName,
            edge.Collection,
            child.Shape.WithOwnerKey(owned),
            shared,
            edge.Child == child.EntityType ? null : edge.Child
        );

        ownerKeys[child.EntityType] = key;

        return new ChildSelection(key.Shape, edge.ForeignKey);
    }

    /// <summary>
    /// The key columns the collection writes itself, the ones that are no column of the child, and for
    /// each leaf the child's ordinal of the column it writes instead (-1 for an owned leaf;
    /// <see langword="null"/> when every leaf is owned). A column of the child that differs from a key
    /// column only in case is refused, because query results are matched ignoring case (TORP0026); an
    /// exact match is refused for a single-column key (ADR-0019) and shared for a composite one
    /// (ADR-0026, Decision 4), whose child writes it, unless nothing is left to write.
    /// </summary>
    private static (string[] Owned, int[]? Shared) OwnedKeyColumns(
        EntityModel owner,
        OneToManyEdge edge,
        EntityModel child
    )
    {
        var key = edge.ForeignKey;
        var owned = new List<string>();
        var shared = new int[key.Count];

        for (var leaf = 0; leaf < key.Count; leaf++)
        {
            var column = key[leaf];
            var match = MatchingColumn(child, column);

            shared[leaf] = -1;

            if (match < 0)
            {
                owned.Add(column);

                continue;
            }

            var name = child.Shape.ColumnAt(match);

            if (!key.IsComposite || name != column || !LendsColumn(child, match))
            {
                throw Fail(
                    owner,
                    edge,
                    key.IsComposite && name == column
                        ? $"its key column '{column}' is a column of '{child.EntityName}' that is not a leaf of its key; a composite key shares a column of the child only with its key (ADR-0026)"
                        : $"its key column '{column}' is a column of '{child.EntityName}' already ('{name}'); a key-owning collection's key is not a member of its child"
                );
            }

            shared[leaf] = match;
        }

        if (owned.Count == 0)
        {
            throw Fail(
                owner,
                edge,
                $"every key column {key} is a column of '{child.EntityName}' already, so the collection would write nothing"
            );
        }

        return ([.. owned], owned.Count == key.Count ? null : shared);
    }

    /// <summary>
    /// Whether a composite owner key may share the child's column (ADR-0026), by the rule the generator
    /// applies (TORP0117, TORP0006): only a leaf of the child's key lends its column, because no UPDATE
    /// changes it.
    /// </summary>
    private static bool LendsColumn(EntityModel child, int ordinal) =>
        child.Shape.KeyOrdinals.Contains(ordinal);

    /// <summary>The ordinal of the child's column that has the name, ignoring case, or -1.</summary>
    private static int MatchingColumn(EntityModel child, string column)
    {
        for (var ordinal = 0; ordinal < child.Shape.ColumnCount; ordinal++)
        {
            if (
                string.Equals(
                    child.Shape.ColumnAt(ordinal),
                    column,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                return ordinal;
            }
        }

        return -1;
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

    /// <summary>The filter a collection of one subtype adds to its selects; a collection of a root or a flat entity has none.</summary>
    private static DiscriminatorFilter? FilterOf(
        EntityModel owner,
        OneToManyEdge edge,
        HierarchyRoots roots
    )
    {
        if (!roots.TryGetFilter(edge.Child, out var filter))
        {
            return null;
        }

        return filter
            ?? throw Fail(
                owner,
                edge,
                $"'{edge.Child.Name}' is a subclass registered without its discriminator values, so its rows cannot be told from its siblings'; register it with AddSubclass<TRoot, TSub>(DiscriminatorFilter)"
            );
    }

    /// <summary>
    /// The columns of the references that write the key of an inverse collection: the reference
    /// points at the owner (or a base of the type declaring the collection, within one hierarchy)
    /// and every member of the collection has it.
    /// </summary>
    private static List<KeyColumns> WritingReferenceColumns(
        EntityModel child,
        EntityModel owner,
        OneToManyEdge edge,
        HierarchyRoots roots
    )
    {
        var columns = new List<KeyColumns>();

        foreach (var reference in child.Associations.ManyToOne)
        {
            if (
                roots.RootOf(reference.Target) == owner.EntityType
                && edge.Field.EntityType.IsAssignableTo(reference.Target)
                && (
                    reference.DeclaringType is not { } declaring
                    || edge.Child.IsAssignableTo(declaring)
                )
            )
            {
                columns.Add(reference.Columns);
            }
        }

        return columns;
    }

    /// <summary>
    /// Whether a member of a key-owning collection also references its owner's hierarchy. A
    /// reference only a sibling of the member declares is not one of its members.
    /// </summary>
    private static bool ReferencesOwner(
        EntityModel child,
        EntityModel owner,
        OneToManyEdge edge,
        HierarchyRoots roots
    )
    {
        foreach (var reference in child.Associations.ManyToOne)
        {
            if (
                roots.RootOf(reference.Target) == owner.EntityType
                && (
                    reference.DeclaringType is not { } declaring
                    || edge.Child.IsAssignableTo(declaring)
                    || declaring.IsAssignableTo(edge.Child)
                )
            )
            {
                return true;
            }
        }

        return false;
    }

    private static string Quoted(List<KeyColumns> columns) =>
        string.Join(", ", columns.Select(key => key.ToString()));

    private static InvalidOperationException Fail(
        EntityModel owner,
        OneToManyEdge edge,
        string reason
    ) =>
        new($"The collection '{edge.Collection}' of '{owner.EntityName}' is not usable: {reason}.");

    private readonly record struct BackReferenceClaim(
        Type Child,
        KeyColumns Key,
        string Collection
    );
}
