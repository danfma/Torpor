using System;
using System.Collections.Generic;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Associations;

/// <summary>
/// Checks the many-to-many edges of the registered models against each other (ADR-0035): targets,
/// key columns, join table names, tenancy and the two sides of a bidirectional association. The
/// generator refuses the same at build time (TORP0170 to TORP0182); this is the guard of a catalog
/// built by hand or from another version.
/// </summary>
internal static class ManyToManyEdges
{
    /// <summary>Verifies every many-to-many edge of the registered models.</summary>
    /// <param name="models">The registered models by slot index.</param>
    /// <param name="byType">The same models by entity type.</param>
    /// <param name="roots">The hierarchies; a subtype's rows are its root's (ADR-0034, §4.2).</param>
    /// <exception cref="InvalidOperationException">An edge is not usable.</exception>
    public static void Verify(
        ReadOnlySpan<EntityModel?> models,
        Dictionary<Type, EntityModel> byType,
        HierarchyRoots roots
    )
    {
        var tables = TablesOf(models);

        foreach (var owner in models)
        {
            if (owner is null)
            {
                continue;
            }

            var inverses = new HashSet<(Type, string)>();

            foreach (var edge in owner.Associations.ManyToMany)
            {
                var target = TargetOf(owner, edge, byType, roots);

                if (!edge.IsInverse)
                {
                    VerifyOwning(owner, edge, target);
                    Claim(tables, owner, edge);

                    continue;
                }

                if (!inverses.Add((edge.Target, edge.InverseField!)))
                {
                    throw Fail(
                        owner,
                        edge,
                        $"another collection is already the inverse of '{edge.InverseField}' of '{target.EntityName}'"
                    );
                }

                VerifyInverse(owner, edge, target);
            }
        }
    }

    private static EntityModel TargetOf(
        EntityModel owner,
        ManyToManyEdge edge,
        Dictionary<Type, EntityModel> byType,
        HierarchyRoots roots
    )
    {
        if (!byType.TryGetValue(roots.RootOf(edge.Target), out var target))
        {
            throw Fail(
                owner,
                edge,
                $"'{edge.Target.FullName}' has no mapping in this session factory. Register its mapping too"
            );
        }

        if (!owner.Shape.IsTenantScoped && target.Shape.IsTenantScoped)
        {
            throw Fail(
                owner,
                edge,
                $"global entity '{owner.EntityName}' cannot associate with tenant-scoped entity '{target.EntityName}'"
            );
        }

        return target;
    }

    private static void VerifyOwning(EntityModel owner, ManyToManyEdge edge, EntityModel target)
    {
        if (owner.EntityType == target.EntityType)
        {
            foreach (var column in edge.OwnerKey.Names)
            {
                foreach (var other in edge.TargetKey.Names)
                {
                    if (string.Equals(column, other, StringComparison.OrdinalIgnoreCase))
                    {
                        throw Fail(
                            owner,
                            edge,
                            $"a self-referential association cannot use column '{column}' for both sides"
                        );
                    }
                }
            }
        }

        try
        {
            // The join statements' own metadata checks key counts, duplicates, shared types and tenancy.
            _ = JoinOf(owner, edge, target, edge.TenantColumn);
        }
        catch (ArgumentException exception)
        {
            throw Fail(owner, edge, ReasonOf(exception), exception);
        }
    }

    /// <summary>
    /// Gets what the statements of an entity's many-to-many collections are rendered from, in
    /// declaration order; <see cref="Verify"/> has passed, so every target and owning side exists.
    /// </summary>
    public static ChildSelection[] Selections(
        EntityModel owner,
        Dictionary<Type, EntityModel> byType,
        HierarchyRoots roots
    )
    {
        var edges = owner.Associations.ManyToMany;

        if (edges.IsEmpty)
        {
            return [];
        }

        var selections = new ChildSelection[edges.Length];

        for (var index = 0; index < edges.Length; index++)
        {
            var edge = edges[index];
            var target = byType[roots.RootOf(edge.Target)];
            var tenantColumn = edge.TenantColumn ?? InheritedTenantColumn(owner, edge, target);

            var filter = roots.FilterOf(edge.Target);

            selections[index] = new ChildSelection(
                target.Shape,
                edge.TargetKey,
                filter,
                JoinOf(owner, edge, target, tenantColumn, filter)
            );
        }

        return selections;
    }

    // An inverse side that names no tenant column reads the one of the side that owns the table.
    private static string? InheritedTenantColumn(
        EntityModel owner,
        ManyToManyEdge edge,
        EntityModel target
    )
    {
        if (!edge.IsInverse)
        {
            return null;
        }

        return OwningSideOf(owner, edge, target) is { } owning
            ? TenantColumnOf(owning, target)
            : null;
    }

    private static ManyToManyEdge? OwningSideOf(
        EntityModel owner,
        ManyToManyEdge inverse,
        EntityModel target
    )
    {
        foreach (var owning in target.Associations.ManyToMany)
        {
            if (
                !owning.IsInverse
                && owning.Collection == inverse.InverseField
                && owning.Target == owner.EntityType
            )
            {
                return owning;
            }
        }

        return null;
    }

    private static JoinTable JoinOf(
        EntityModel owner,
        ManyToManyEdge edge,
        EntityModel target,
        string? tenantColumn,
        DiscriminatorFilter? filter = null
    )
    {
        // A shared column's types are compared only when both sides describe their columns.
        var described = owner.ColumnDefinitions.Count > 0 && target.ColumnDefinitions.Count > 0;

        return new JoinTable(
            edge.JoinTable,
            owner.Shape,
            target.Shape,
            edge.OwnerKey,
            edge.TargetKey,
            tenantColumn,
            described ? owner.ColumnDefinitions : null,
            described ? target.ColumnDefinitions : null,
            filter
        );
    }

    private static void VerifyInverse(EntityModel owner, ManyToManyEdge edge, EntityModel target)
    {
        if (OwningSideOf(owner, edge, target) is not { } owning)
        {
            throw Fail(
                owner,
                edge,
                $"'{target.EntityName}' has no owning many-to-many collection '{edge.InverseField}' of '{owner.EntityName}'"
            );
        }

        if (
            owning.JoinTable != edge.JoinTable
            || !owning.OwnerKey.Equals(edge.TargetKey)
            || !owning.TargetKey.Equals(edge.OwnerKey)
            || (edge.TenantColumn is { } declared && declared != TenantColumnOf(owning, target))
        )
        {
            throw Fail(
                owner,
                edge,
                $"its join table, key columns or tenant column differ from those of '{edge.InverseField}' of '{target.EntityName}'"
            );
        }
    }

    /// <summary>The message without the parameter name .NET appends, which means nothing to a mapping.</summary>
    // With UseSystemResourceKeys the suffix reads differently: then the whole message stays.
    internal static string ReasonOf(ArgumentException exception)
    {
        var suffix = $" (Parameter '{exception.ParamName}')";

        var message = exception.Message.EndsWith(suffix, StringComparison.Ordinal)
            ? exception.Message[..^suffix.Length]
            : exception.Message;

        return message.TrimEnd('.');
    }

    // What an omitted tenant column stands for: the one of the entity that owns the join table.
    private static string? TenantColumnOf(ManyToManyEdge owning, EntityModel owner) =>
        owning.TenantColumn
        ?? (owner.Shape.IsTenantScoped ? owner.Shape.ColumnAt(owner.Shape.TenantOrdinal) : null);

    /// <summary>The tables no join table may take: the entities' and the element collections'.</summary>
    private static Dictionary<string, (TableName Table, string Claimer)> TablesOf(
        ReadOnlySpan<EntityModel?> models
    )
    {
        var tables = new Dictionary<string, (TableName, string)>(StringComparer.OrdinalIgnoreCase);

        foreach (var model in models)
        {
            if (model is null)
            {
                continue;
            }

            tables.TryAdd(KeyOf(model.Shape.Table), (model.Shape.Table, model.EntityName));

            foreach (var bag in model.Associations.ElementCollections)
            {
                tables.TryAdd(
                    KeyOf(bag.Table),
                    (bag.Table, $"{model.EntityName}.{bag.Collection}")
                );
            }
        }

        return tables;
    }

    private static void Claim(
        Dictionary<string, (TableName Table, string Claimer)> tables,
        EntityModel owner,
        ManyToManyEdge edge
    )
    {
        var claimer = $"{owner.EntityName}.{edge.Collection}";

        if (tables.TryAdd(KeyOf(edge.JoinTable), (edge.JoinTable, claimer)))
        {
            return;
        }

        var (table, first) = tables[KeyOf(edge.JoinTable)];

        throw Fail(
            owner,
            edge,
            table == edge.JoinTable
                ? $"its join table '{edge.JoinTable}' is already the table of '{first}'"
                : $"its join table '{edge.JoinTable}' differs only in letter case from '{table}' of '{first}'"
        );
    }

    // A separator no identifier holds keeps schema "a" + name "b.c" apart from schema "a.b" + name "c".
    private static string KeyOf(TableName table) => $"{table.Schema}\0{table.Name}";

    private static InvalidOperationException Fail(
        EntityModel owner,
        ManyToManyEdge edge,
        string reason,
        Exception? cause = null
    ) =>
        new(
            $"The collection '{edge.Collection}' of '{owner.EntityName}' is not usable: {reason}.",
            cause
        );
}
