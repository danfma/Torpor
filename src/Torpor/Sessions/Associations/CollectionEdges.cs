using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Sessions.Associations;

/// <summary>
/// Resolves the collection edges of the registered models against each other (ADR-0009, Decision 6):
/// every edge must name a registered child that has the foreign key column the edge loads by, and
/// that column must be the one of the child's many-to-one reference back to the owner, which writes
/// the key; no two collections of one owner may name the same back-reference. The generator checks
/// the same rules at build time (TORP0033, TORP0035, TORP0037); this is the guard for a catalog
/// built by hand or from another version.
/// </summary>
internal static class CollectionEdges
{
    /// <summary>Resolves the edges of the registered models, by slot index; a slot without collections has none.</summary>
    /// <param name="models">The registered models by slot index.</param>
    /// <returns>For each slot, the selection of each of its collection edges, in declaration order.</returns>
    /// <exception cref="InvalidOperationException">An edge names an unregistered child, a column the child lacks, or a child that does not reference the owner.</exception>
    public static ChildSelection[][] Of(ReadOnlySpan<EntityModel?> models)
    {
        var byType = new Dictionary<Type, EntityModel>();

        foreach (var model in models)
        {
            if (model is not null)
            {
                byType[model.EntityType] = model;
            }
        }

        var selections = new ChildSelection[models.Length][];

        for (var index = 0; index < models.Length; index++)
        {
            selections[index] = models[index] is { } owner ? Resolve(owner, byType) : [];
        }

        return selections;
    }

    private static ChildSelection[] Resolve(EntityModel owner, Dictionary<Type, EntityModel> byType)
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

            if (!backReferences.TryAdd((edge.Child, edge.ForeignKeyColumn), edge.Collection))
            {
                throw Fail(
                    owner,
                    edge,
                    $"the collection '{backReferences[(edge.Child, edge.ForeignKeyColumn)]}' already loads '{child.EntityName}' by the column '{edge.ForeignKeyColumn}', so both would hold the same rows"
                );
            }

            selections[index] = new ChildSelection(child.Shape, edge.ForeignKeyColumn);
        }

        return selections;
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
