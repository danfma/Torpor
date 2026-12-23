using System;
using System.Collections.Generic;

namespace Torpor.Sessions.Associations;

/// <summary>
/// Refuses a many-to-many whose owner or target is in a table-per-hierarchy (ADR-0035, limits of
/// Slice 1). The generator refuses the same at build time (TORP0166); this is the guard of a catalog
/// built by hand or from another version. ADR-0034 Slice 5 should lift it, with ADR-0035 Slices 2 and 3.
/// </summary>
internal static class ManyToManyHierarchyLimit
{
    /// <summary>Verifies the many-to-many edges of the registered models.</summary>
    /// <param name="models">The registered models, the subclasses not among them.</param>
    /// <param name="roots">The hierarchies of the registered subclasses.</param>
    /// <exception cref="InvalidOperationException">An edge declares or targets a type of a hierarchy.</exception>
    public static void Verify(ReadOnlySpan<EntityModel?> models, HierarchyRoots roots)
    {
        var hierarchyRoots = new HashSet<Type>();

        foreach (var model in models)
        {
            if (model is { Shape.DiscriminatorOrdinal: >= 0 })
            {
                hierarchyRoots.Add(model.EntityType);
            }
        }

        foreach (var owner in models)
        {
            if (owner is null)
            {
                continue;
            }

            foreach (var edge in owner.Associations.ManyToMany)
            {
                if (
                    hierarchyRoots.Contains(owner.EntityType)
                    || hierarchyRoots.Contains(roots.RootOf(edge.Target))
                )
                {
                    throw new InvalidOperationException(
                        $"The collection '{edge.Collection}' of '{owner.EntityName}' is not usable: a many-to-many is not supported yet with table-per-hierarchy inheritance, on either side."
                    );
                }
            }
        }
    }
}
