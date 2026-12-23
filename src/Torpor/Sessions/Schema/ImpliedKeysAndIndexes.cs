using System;
using System.Collections.Generic;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Schema;

namespace Torpor.Sessions.Schema;

/// <summary>
/// Gives the expected tables the primary keys, foreign keys and indexes the mappings imply
/// (ADR-0040, Decision 4). It only describes: what a script cannot write is left out here and is
/// refused where the script is written. A class hierarchy is one table, which holds the keys and
/// indexes of every type's associations, and a reference to a subtype is a reference to it.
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
            // Compile refuses an unmapped target.
            AddForeignKey(
                model.Shape.Table,
                TenantColumnOf(model.Shape),
                edge.Columns,
                _entities[edge.Target].Shape
            );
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
            var child = _entities[edge.Child];
            var tenant = TenantColumnOf(child.Shape);

            if (edge.OwnsKey)
            {
                AddOwnedForeignKey(owner, child, tenant, edge);
            }

            _tables[child.Shape.Table].AddIndex(TenantFirst(tenant, edge.ForeignKey));
        }
    }

    /// <summary>
    /// The foreign key of a key-owning collection. A global child of a tenant-owned owner cannot
    /// hold it: that is recorded, and the creation script refuses it.
    /// </summary>
    private void AddOwnedForeignKey(
        EntityModel owner,
        EntityModel child,
        string? tenant,
        OneToManyEdge edge
    )
    {
        if (owner.Shape.IsTenantScoped && tenant is null)
        {
            _tables[child.Shape.Table]
                .AddUnreferenceableOwner(
                    new UnreferenceableOwner(edge.Collection, owner.EntityName, child.EntityName)
                );
        }
        else
        {
            AddForeignKey(child.Shape.Table, tenant, edge.ForeignKey, owner.Shape);
        }
    }

    private void AddElementTables(EntityModel owner, ReadOnlySpan<Sql.Syntax.ElementTable> elements)
    {
        foreach (var element in elements)
        {
            AddForeignKey(element.Table, element.TenantColumn, element.ForeignKey, owner.Shape);
            _tables[element.Table].AddIndex(TenantFirst(element.TenantColumn, element.ForeignKey));
        }
    }

    /// <summary>
    /// A join table is the set of its links: its primary key, a foreign key to each side, and an
    /// index on the columns of the foreign key to the target, for the loads from the other side and
    /// the delete of a target. Those are the target key, after the tenant column when the target has
    /// a tenant: a global target is deleted by its key alone, and has no inverse side to a
    /// tenant-owned owner.
    /// </summary>
    private void AddJoinTable(MappedJoinTable joinTable)
    {
        var table = joinTable.Join.Table;
        var tenant = joinTable.Join.JoinTenantColumn;
        var expected = _tables[table];

        expected.ClaimPrimaryKey(expected.Entity, TenantFirst(tenant, joinTable.LinkColumns()));
        AddForeignKey(table, tenant, joinTable.Join.OwnerKey, joinTable.Owner.Shape);
        AddForeignKey(table, tenant, joinTable.Join.TargetKey, joinTable.Target.Shape);

        expected.AddIndex(
            ReferencingColumns(tenant, joinTable.Join.TargetKey, joinTable.Target.Shape)
        );
    }

    /// <summary>
    /// Adds the foreign key of those columns. A global table never references a tenant-owned one
    /// here: Compile refuses the reference, and the owner of a collection is recorded instead.
    /// </summary>
    private void AddForeignKey(
        TableName table,
        string? tenant,
        KeyColumns columns,
        EntityShape target
    )
    {
        _tables[table]
            .AddForeignKey(
                ReferencingColumns(tenant, columns, target),
                target.Table,
                PrimaryKeyOf(target)
            );
    }

    /// <summary>Adds the keys and indexes of the entities, their element tables and their join tables.</summary>
    /// <param name="tables">Every table the mappings use, by name, with its columns.</param>
    /// <param name="entities">The compiled entities.</param>
    /// <param name="joinTables">The join tables of those entities.</param>
    public static void AddTo(
        IReadOnlyDictionary<TableName, ExpectedTable> tables,
        ReadOnlySpan<CompiledEntity?> entities,
        IReadOnlyList<MappedJoinTable> joinTables
    )
    {
        var keys = new ImpliedKeysAndIndexes(tables);

        // Every entity is known, with its key, before the first edge that names it. A subtype has the
        // table and the key of its root.
        foreach (var entity in entities)
        {
            if (entity?.Model is SubclassModel subtype)
            {
                keys._entities[subtype.EntityType] = subtype.RootModel;
            }
            else if (entity?.Model is { } model)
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

        foreach (var joinTable in joinTables)
        {
            keys.AddJoinTable(joinTable);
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

    /// <summary>
    /// The columns of a foreign key: to a tenant-owned target they carry the tenant of the
    /// referencing table; to a global one they carry none.
    /// </summary>
    private static KeyColumns ReferencingColumns(
        string? tenant,
        KeyColumns columns,
        EntityShape target
    ) => target.IsTenantScoped ? TenantFirst(tenant, columns) : columns;

    private static string? TenantColumnOf(EntityShape shape) =>
        shape.IsTenantScoped ? shape.ColumnAt(shape.TenantOrdinal) : null;

    private static KeyColumns TenantFirst(string? tenant, KeyColumns columns) =>
        tenant is null ? columns : KeyColumns.Of([tenant, .. columns.Names]);
}
