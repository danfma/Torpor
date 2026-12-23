using System;
using System.Collections.Generic;
using Torpor.Layout;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Schema;

/// <summary>
/// Describes every table the mappings use, with each column they read or write: the shape's columns
/// with their definitions, the owner key a key-owning collection adds to its child's table, the
/// element tables, the join tables (<see cref="MappedJoinTable"/>), and the keys and indexes of
/// <see cref="ImpliedKeysAndIndexes"/>.
/// </summary>
internal sealed class MappedTables
{
    private readonly Dictionary<TableName, ExpectedTable> _tables = [];
    private readonly List<ExpectedTable> _ordered = [];
    private readonly Dictionary<Type, EntityModel> _entities = [];

    private MappedTables() { }

    private ExpectedTable TableOf(EntityModel model)
    {
        if (!_tables.TryGetValue(model.Shape.Table, out var table))
        {
            _tables[model.Shape.Table] = table = new ExpectedTable(
                model.Shape.Table,
                model.EntityName
            );

            _ordered.Add(table);
        }

        return table;
    }

    private void AddColumns(EntityModel model)
    {
        var table = TableOf(model);
        var definitions = model.ColumnDefinitions;

        if (model.Shape.DiscriminatorOrdinal >= 0)
        {
            table.StoreDiscriminator(model.Shape.ColumnAt(model.Shape.DiscriminatorOrdinal));
        }

        for (var ordinal = 0; ordinal < model.Shape.ColumnCount; ordinal++)
        {
            table.Add(
                model.EntityName,
                new ExpectedColumn(
                    model.Shape.ColumnAt(ordinal),
                    ExpectedDefinitionFor(model, ordinal, definitions),
                    ComparesNullability: true,
                    IsGenerated: model.Shape.IsVersionGenerated
                        && ordinal == model.Shape.VersionOrdinal
                ),
                ColumnOrigin.Mapped
            );
        }
    }

    private void AddOwnerKeys(EntityModel owner)
    {
        foreach (var edge in owner.Associations.OneToMany)
        {
            if (edge.OwnsKey)
            {
                // CollectionEdges.Of refused a child that is not mapped when the catalog was compiled.
                AddOwnerKey(owner, _entities[edge.Child], edge);
            }
        }
    }

    /// <summary>
    /// The owner key holds the owner's key: its columns pair with the owner's key columns by
    /// position (ADR-0026). A column the child maps itself (a shared key leaf) is expected already,
    /// with the child's own definition, so <see cref="ExpectedTable.Add"/> keeps it. Of a child that
    /// is a subtype, the column is nullable: the other rows of its table leave it out. A key leaf the
    /// hierarchy's root maps is written by every row all the same.
    /// </summary>
    private void AddOwnerKey(EntityModel owner, EntityModel child, OneToManyEdge edge)
    {
        var keyOrdinals = owner.Shape.KeyOrdinals;

        // CollectionEdges.Of refused any other count when the catalog was compiled.
        if (edge.ForeignKey.Count != keyOrdinals.Length)
        {
            throw new InvalidOperationException(
                $"Invariant: the key-owning collection '{edge.Collection}' of '{owner.EntityName}' names {edge.ForeignKey.Count} key column(s) for a key of {keyOrdinals.Length}."
            );
        }

        // Only the members of a subtype write the key: any other row of the hierarchy is inserted
        // without it. The column is held to that even when the subtree covers every concrete type,
        // which the catalog cannot tell (ADR-0034, §4.2).
        var subtypeMembers =
            child is SubclassModel
                ? $"the '{edge.Child.Name}' members of {owner.EntityType.Name}.{edge.Collection}"
                : null;

        for (var position = 0; position < edge.ForeignKey.Count; position++)
        {
            var column = edge.ForeignKey[position];
            var key = DefinitionOf(owner, keyOrdinals[position]);
            var isRootColumn = child.Shape.Columns[..child.Shape.RootColumnCount].Contains(column);

            TableOf(child)
                .Add(
                    owner.EntityName,
                    new ExpectedColumn(
                        column,
                        key?.For(column, isNullable: child is SubclassModel),
                        ComparesNullability: false,
                        OnlyWriter: isRootColumn ? null : subtypeMembers
                    ),
                    ColumnOrigin.OwnerKey
                );
        }
    }

    private void AddElementTables(EntityModel owner, ReadOnlySpan<ElementTable> elementTables)
    {
        for (var index = 0; index < elementTables.Length; index++)
        {
            var edge = owner.Associations.ElementCollections[index];

            var expected = new ExpectedTable(
                elementTables[index].Table,
                $"{owner.EntityName}.{edge.Collection}"
            );

            AddElementColumns(expected, owner, elementTables[index]);

            _tables[expected.Table] = expected;
            _ordered.Add(expected);
        }
    }

    private void AddJoinTables(List<MappedJoinTable> joinTables)
    {
        // CollectionEdges.Of refused a join table that another mapping uses.
        foreach (var joinTable in joinTables)
        {
            var expected = joinTable.Describe();

            _tables.Add(expected.Table, expected);
            _ordered.Add(expected);
        }
    }

    private static void AddElementColumns(
        ExpectedTable expected,
        EntityModel owner,
        ElementTable elementTable
    )
    {
        var keyOrdinals = owner.Shape.KeyOrdinals;

        for (var position = 0; position < elementTable.ForeignKey.Count; position++)
        {
            var column = elementTable.ForeignKey[position];
            var key = DefinitionOf(owner, keyOrdinals[position]);

            AddElementColumn(
                expected,
                new ExpectedColumn(
                    column,
                    key?.For(column, isNullable: false),
                    ComparesNullability: true
                )
            );
        }

        if (elementTable.TenantColumn is { } tenantColumn)
        {
            var tenant = DefinitionOf(owner, owner.Shape.TenantOrdinal);

            AddElementColumn(
                expected,
                new ExpectedColumn(
                    tenantColumn,
                    tenant?.For(tenantColumn, isNullable: false),
                    ComparesNullability: true
                )
            );
        }

        foreach (var column in elementTable.ElementColumns)
        {
            AddElementColumn(
                expected,
                new ExpectedColumn(column.Name, column, ComparesNullability: true)
            );
        }
    }

    /// <summary>Describes the tables of the compiled entities.</summary>
    /// <param name="entities">The compiled entities.</param>
    /// <returns>The tables: those of the entities first, then the element and the join tables.</returns>
    public static List<ExpectedTable> Of(ReadOnlySpan<CompiledEntity?> entities)
    {
        var mapped = new MappedTables();

        // Every entity is known before a collection names it as its child.
        foreach (var entity in entities)
        {
            if (entity?.Model is { } model)
            {
                mapped._entities[model.EntityType] = model;
            }
        }

        foreach (var entity in entities)
        {
            if (entity?.Model is { } model && model is not SubclassModel)
            {
                mapped.AddColumns(model);
            }
        }

        foreach (var entity in entities)
        {
            if (entity?.Model is { } owner && owner is not SubclassModel)
            {
                mapped.AddOwnerKeys(owner);
                mapped.AddElementTables(owner, entity.Statements.ElementTables);
            }
        }

        var joinTables = MappedJoinTable.Of(entities);

        mapped.AddJoinTables(joinTables);
        ImpliedKeysAndIndexes.AddTo(mapped._tables, entities, joinTables);

        return mapped._ordered;
    }

    /// <summary>The definition of a column, or <see langword="null"/> for a model without any.</summary>
    private static ColumnDefinition? DefinitionOf(EntityModel model, int ordinal) =>
        model.ColumnDefinitions.Count > 0 ? model.ColumnDefinitions[ordinal] : null;

    private static void AddElementColumn(ExpectedTable table, ExpectedColumn column) =>
        table.Add(table.Entity, column, ColumnOrigin.Collection);

    private static ColumnDefinition? ExpectedDefinitionFor(
        EntityModel model,
        int ordinal,
        IReadOnlyList<ColumnDefinition> definitions
    )
    {
        if (definitions.Count == 0)
        {
            return null;
        }

        var definition = definitions[ordinal];

        if (model.Shape.DiscriminatorOrdinal < 0)
        {
            return definition;
        }

        return (ordinal - model.Shape.DiscriminatorOrdinal) switch
        {
            0 => definition.For(definition.Name, isNullable: false),
            > 0 => definition.For(definition.Name, isNullable: true),
            _ => definition,
        };
    }
}
