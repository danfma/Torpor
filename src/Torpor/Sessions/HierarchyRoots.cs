using System;
using System.Collections.Generic;
using Torpor.Sessions.Associations;

namespace Torpor.Sessions;

/// <summary>
/// Which table-per-hierarchy root each registered subclass belongs to (ADR-0034, §4.1 and §4.2).
/// A subclass has no rows, identity map or flush rank of its own, so whatever resolves an
/// association by entity type resolves it through the root.
/// </summary>
internal sealed class HierarchyRoots
{
    private readonly Dictionary<Type, SubclassEntry> _subclasses;

    private HierarchyRoots(Dictionary<Type, SubclassEntry> subclasses) => _subclasses = subclasses;

    /// <summary>Gets the roots of a catalog without subclasses.</summary>
    public static HierarchyRoots None { get; } = new([]);

    /// <summary>
    /// Indexes the subclasses against their roots and verifies that each registration names a
    /// table-per-hierarchy root, that the discriminator filters of the subclasses agree with their
    /// inheritance, and that each association an entity declares on one of its subtypes declares it
    /// on a registered one.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A subclass names a subclass, an unregistered or a flat root, two filters disagree with the
    /// inheritance of their types, or an association is declared on a type that is not a registered
    /// subclass of its entity.
    /// </exception>
    public static HierarchyRoots Of(
        ReadOnlySpan<EntityModel?> models,
        ReadOnlySpan<SubclassEntry?> subclasses
    )
    {
        var indexed = new Dictionary<Type, SubclassEntry>();

        foreach (var entry in subclasses)
        {
            if (entry is null)
            {
                continue;
            }

            VerifyRoot(entry, models, subclasses);
            indexed[entry.SubType] = entry;
        }

        SubtypeDiscriminators.Verify(indexed.Values);

        var roots = new HierarchyRoots(indexed);

        foreach (var model in models)
        {
            if (model is not null)
            {
                roots.VerifyDeclaringTypes(model);
            }
        }

        return roots;
    }

    /// <summary>Gets the root of a registered subclass; any other type is its own root.</summary>
    public Type RootOf(Type type) =>
        _subclasses.TryGetValue(type, out var entry) ? entry.RootType : type;

    /// <summary>
    /// Gets the discriminator filter a select of <paramref name="type"/> alone needs, or
    /// <see langword="null"/> for a type that is not a subclass.
    /// </summary>
    /// <returns>Whether the type is a registered subclass.</returns>
    public bool TryGetFilter(Type type, out DiscriminatorFilter? filter)
    {
        var found = _subclasses.TryGetValue(type, out var entry);

        filter = entry?.Discriminator;

        return found;
    }

    private static void VerifyRoot(
        SubclassEntry entry,
        ReadOnlySpan<EntityModel?> models,
        ReadOnlySpan<SubclassEntry?> subclasses
    )
    {
        if (entry.RootSlot >= models.Length || models[entry.RootSlot] is not { } root)
        {
            if (entry.RootSlot < subclasses.Length && subclasses[entry.RootSlot] is { } parent)
            {
                throw new InvalidOperationException(
                    $"Subclass '{entry.SubName}' cannot point to '{parent.SubName}', which is itself registered as a subclass. Register subclasses directly against the hierarchy root '{parent.RootName}'."
                );
            }

            throw new InvalidOperationException(
                $"Subclass '{entry.SubName}' references unregistered root entity '{entry.RootName}'."
            );
        }

        if (root.Shape.DiscriminatorOrdinal < 0)
        {
            throw new InvalidOperationException(
                $"Subclass '{entry.SubName}' references root entity '{root.EntityName}', which is not a table-per-hierarchy root (DiscriminatorOrdinal is -1)."
            );
        }
    }

    private void VerifyDeclaringTypes(EntityModel model)
    {
        foreach (var edge in model.Associations.ManyToOne)
        {
            if (edge.DeclaringType is { } declaring)
            {
                VerifyDeclaringType(model, declaring);
            }
        }

        foreach (var edge in model.Associations.OneToMany)
        {
            VerifyDeclaringType(model, edge.Field.EntityType);
        }

        foreach (var edge in model.Associations.ElementCollections)
        {
            VerifyDeclaringType(model, edge.OwnerType);
        }
    }

    private void VerifyDeclaringType(EntityModel model, Type declaring)
    {
        if (declaring != model.EntityType && RootOf(declaring) != model.EntityType)
        {
            throw new InvalidOperationException(
                $"Entity '{model.EntityName}' maps an association of '{declaring.FullName}', which is not registered as its subclass. Register it with AddSubclass."
            );
        }
    }
}
