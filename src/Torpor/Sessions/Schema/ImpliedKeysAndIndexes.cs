using System;
using System.Collections.Generic;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Schema;

namespace Torpor.Sessions.Schema;

/// <summary>
/// Gives the expected tables the primary keys, foreign keys and indexes the mappings imply
/// (ADR-0040, Decision 4). It only describes: what a script cannot write is left out here and is
/// refused where the script is written. Join tables are not described yet. Of a class hierarchy,
/// the root gets its primary key and the keys and indexes of its own associations. An edge to a
/// subtype, or declared on one, gets none until the slice that describes hierarchies (ADR-0040,
/// slice 3).
/// </summary>
internal sealed class ImpliedKeysAndIndexes
{
    private readonly IReadOnlyDictionary<TableName, ExpectedTable> _tables;
    private readonly Dictionary<Type, EntityModel> _entities = [];

    private ImpliedKeysAndIndexes(IReadOnlyDictionary<TableName, ExpectedTable> tables) =>
        _tables = tables;

    private void AddPrimaryKey(EntityModel model)
    {
        _entities[model.EntityType] = model;

        _tables[model.Shape.Table].ClaimPrimaryKey(model.EntityName, PrimaryKeyOf(model.Shape));
    }

    private void AddReferences(EntityModel model)
    {
        foreach (var edge in model.Associations.ManyToOne)
        {
            // Compile refuses an unmapped target, so a target unknown here is a subtype.
            if (
                IsOwnEdge(model, edge.DeclaringType)
                && _entities.TryGetValue(edge.Target, out var target)
            )
            {
                AddForeignKey(
                    model.Shape.Table,
                    TenantColumnOf(model.Shape),
                    edge.Columns,
                    target.Shape
                );
            }
        }
    }

    /// <summary>
    /// A collection key is indexed on the child's table. A key-owning collection is also the foreign
    /// key; an inverse one has it from the child's many-to-one.
    /// </summary>
    private void AddCollections(EntityModel owner)
    {
        foreach (var edge in owner.Associations.OneToMany)
        {
            // As for a reference: a child unknown here is a subtype.
            if (
                !IsOwnEdge(owner, edge.Field.EntityType)
                || !_entities.TryGetValue(edge.Child, out var child)
            )
            {
                continue;
            }

            var tenant = TenantColumnOf(child.Shape);

            if (edge.OwnsKey)
            {
                AddForeignKey(child.Shape.Table, tenant, edge.ForeignKey, owner.Shape);
            }

            _tables[child.Shape.Table].AddIndex(TenantFirst(tenant, edge.ForeignKey));
        }
    }

    private void AddElementTables(EntityModel owner, ReadOnlySpan<Sql.Syntax.ElementTable> elements)
    {
        for (var index = 0; index < elements.Length; index++)
        {
            if (!IsOwnEdge(owner, owner.Associations.ElementCollections[index].OwnerType))
            {
                continue;
            }

            var element = elements[index];

            AddForeignKey(element.Table, element.TenantColumn, element.ForeignKey, owner.Shape);
            _tables[element.Table].AddIndex(TenantFirst(element.TenantColumn, element.ForeignKey));
        }
    }

    /// <summary>
    /// Whether an edge is one every row of the entity has, rather than one a subtype declares. A
    /// key-only reference that names no declaring type is.
    /// </summary>
    private static bool IsOwnEdge(EntityModel model, Type? declaring) =>
        declaring is null || declaring == model.EntityType;

    /// <summary>
    /// A foreign key to a tenant-owned target carries the tenant of the referencing table; to a
    /// global one it carries none. A global table has no tenant to reference a tenant-owned one with,
    /// so it gets no foreign key.
    /// </summary>
    private void AddForeignKey(
        TableName table,
        string? tenant,
        KeyColumns columns,
        EntityShape target
    )
    {
        // Left out unrecorded. Refusing it (ADR-0040, Decision 6, "tenant-owned owner, key-owning
        // collection, global child") is slice 2's, which has the model record the conflict.
        if (target.IsTenantScoped && tenant is null)
        {
            return;
        }

        _tables[table]
            .AddForeignKey(
                target.IsTenantScoped ? TenantFirst(tenant, columns) : columns,
                target.Table,
                PrimaryKeyOf(target)
            );
    }

    /// <summary>Adds the keys and indexes of the entities and of their element tables.</summary>
    /// <param name="tables">Every table the mappings use, by name, with its columns.</param>
    /// <param name="entities">The compiled entities.</param>
    public static void AddTo(
        IReadOnlyDictionary<TableName, ExpectedTable> tables,
        ReadOnlySpan<CompiledEntity?> entities
    )
    {
        var keys = new ImpliedKeysAndIndexes(tables);

        // Every entity is known, with its key, before the first edge that names it.
        foreach (var entity in entities)
        {
            if (entity?.Model is { } model && model is not SubclassModel)
            {
                keys.AddPrimaryKey(model);
            }
        }

        foreach (var entity in entities)
        {
            if (entity?.Model is { } model && model is not SubclassModel)
            {
                keys.AddReferences(model);
                keys.AddCollections(model);
                keys.AddElementTables(model, entity.Statements.ElementTables);
            }
        }
    }

    /// <summary>The primary key of an entity's table, which is also what a foreign key to it references.</summary>
    private static KeyColumns PrimaryKeyOf(EntityShape shape)
    {
        var columns = new string[shape.KeyOrdinals.Length];

        for (var position = 0; position < columns.Length; position++)
        {
            columns[position] = shape.ColumnAt(shape.KeyOrdinals[position]);
        }

        return TenantFirst(TenantColumnOf(shape), KeyColumns.Of(columns));
    }

    private static string? TenantColumnOf(EntityShape shape) =>
        shape.IsTenantScoped ? shape.ColumnAt(shape.TenantOrdinal) : null;

    private static KeyColumns TenantFirst(string? tenant, KeyColumns columns) =>
        tenant is null ? columns : KeyColumns.Of([tenant, .. columns.Names]);
}
