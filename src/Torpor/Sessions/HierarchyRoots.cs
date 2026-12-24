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

    /// <summary>
    /// Indexes the subclasses against their roots and verifies that each registration names a
    /// table-per-hierarchy root, that each discriminator filter binds the type of the root's column,
    /// that the filters of the subclasses agree with their inheritance, that each association an
    /// entity declares on one of its subtypes declares it on a registered one, and that a reference
    /// of the entity itself has its columns on every row.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A subclass names a subclass, an unregistered or a flat root, a filter does not hold the type of
    /// the discriminator column, two filters disagree with the inheritance of their types, an
    /// association is declared on a type that is not a registered subclass of its entity, or a
    /// reference over a subtype's column names no subtype as its declaring type.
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
            SubtypeDiscriminators.VerifyColumnType(entry, models[entry.RootSlot]!);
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
    public DiscriminatorFilter? FilterOf(Type type) =>
        _subclasses.TryGetValue(type, out var entry) ? entry.Discriminator : null;

    private void VerifyDeclaringTypes(EntityModel model)
    {
        foreach (var edge in model.Associations.ManyToOne)
        {
            var declaring = edge.DeclaringType ?? model.EntityType;

            if (declaring == model.EntityType)
            {
                VerifyColumnsOfEveryRow(model, edge);
            }
            else
            {
                VerifyDeclaringType(model, declaring);
            }
        }

        foreach (var edge in model.Associations.OneToMany)
        {
            VerifyDeclaringType(model, edge.Field.EntityType);
        }

        foreach (var edge in model.Associations.ManyToMany)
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
                $"Entity '{model.EntityName}' maps an association of '{declaring.FullName}', which is not the entity or one of its registered subclasses. Register a subclass with AddSubclass."
            );
        }
    }

    // A reference of the entity itself, or of no declaring type, is a member of every row, which a
    // column of a subtype, laid out after the discriminator, is not. Which columns a subtype writes
    // is not known here, so a subtype's own declaration is taken as given (ADR-0034, §4.2).
    private static void VerifyColumnsOfEveryRow(EntityModel model, ManyToOneEdge edge)
    {
        var shape = model.Shape;

        if (shape.DiscriminatorOrdinal < 0)
        {
            return;
        }

        for (var ordinal = shape.DiscriminatorOrdinal + 1; ordinal < shape.ColumnCount; ordinal++)
        {
            if (edge.Columns.Contains(shape.ColumnAt(ordinal)))
            {
                throw new InvalidOperationException(
                    $"Entity '{model.EntityName}' maps a reference of every row over column '{shape.ColumnAt(ordinal)}', which only a subtype's rows hold. Pass the declaring type: the subtype, to ManyToOneEdge.KeyOnly or as the entity of the reference field."
                );
            }
        }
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
}
