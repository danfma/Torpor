using System;
using System.Collections.Generic;
using Torpor.Sql;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Schema;

/// <summary>
/// The join table of one owning many-to-many collection (ADR-0035, Slice 4), with the two entities
/// it links. The inverse side reads the same table and adds nothing to the schema.
/// </summary>
/// <param name="Owner">The entity that declares the owning side.</param>
/// <param name="Target">The entity its members are, or the root of its class hierarchy.</param>
/// <param name="Collection">The name of the collection field.</param>
/// <param name="Join">The table as the statements of the collection use it.</param>
internal sealed record MappedJoinTable(
    EntityModel Owner,
    EntityModel Target,
    string Collection,
    JoinTable Join
)
{
    /// <summary>
    /// The primary key without the tenant: the owner key, then the target key columns that the two
    /// sides do not share (ADR-0040, Decision 4).
    /// </summary>
    public KeyColumns LinkColumns()
    {
        var columns = new List<string>(Join.OwnerKey.Count + Join.TargetKey.Count);

        foreach (var (column, _, _) in Links())
        {
            columns.Add(column);
        }

        return KeyColumns.Of([.. columns]);
    }

    /// <summary>
    /// The table with the columns validation expects, every one required: the owner key, the target
    /// key and the tenant, a shared column once. Each takes its type from the column it holds.
    /// </summary>
    public ExpectedTable Describe()
    {
        var expected = new ExpectedTable(Join.Table, $"{Owner.EntityName}.{Collection}");

        foreach (var (column, source, ordinal) in Links())
        {
            Add(expected, column, source, ordinal);
        }

        if (Join.JoinTenantColumn is { } tenant)
        {
            Add(expected, tenant, Owner, Owner.Shape.TenantOrdinal);
        }

        return expected;
    }

    // The columns of one link, each with the entity column it takes its type from.
    private IEnumerable<(string Column, EntityModel Source, int Ordinal)> Links()
    {
        for (var position = 0; position < Join.OwnerKey.Count; position++)
        {
            yield return (Join.OwnerKey[position], Owner, Owner.Shape.KeyOrdinals[position]);
        }

        for (var position = 0; position < Join.TargetKey.Count; position++)
        {
            if (Join.SharedOwnerIndices[position] < 0)
            {
                yield return (Join.TargetKey[position], Target, Target.Shape.KeyOrdinals[position]);
            }
        }
    }

    /// <summary>Lists the join tables of the compiled entities.</summary>
    /// <param name="entities">The compiled entities.</param>
    /// <returns>One per owning many-to-many collection, in the order of the entities.</returns>
    public static List<MappedJoinTable> Of(ReadOnlySpan<CompiledEntity?> entities)
    {
        // A class hierarchy shares one table and declares a collection on its root, so a subtype
        // lists no table of its own and a subtype target stands for the root. The catalog refuses
        // both until ADR-0035, Slice 3, lifts that limit.
        var models = new Dictionary<Type, EntityModel>();

        foreach (var entity in entities)
        {
            if (entity?.Model is { } model)
            {
                models[model.EntityType] = model is SubclassModel subtype
                    ? subtype.RootModel
                    : model;
            }
        }

        var joinTables = new List<MappedJoinTable>();

        foreach (var entity in entities)
        {
            if (entity?.Model is not { } owner || owner is SubclassModel)
            {
                continue;
            }

            var edges = owner.Associations.ManyToMany;

            for (var index = 0; index < edges.Length; index++)
            {
                var edge = edges[index];

                if (!edge.IsInverse)
                {
                    joinTables.Add(
                        new MappedJoinTable(
                            owner,
                            models[edge.Target],
                            edge.Collection,
                            entity.Statements.JoinTables[index]
                        )
                    );
                }
            }
        }

        return joinTables;
    }

    private static void Add(ExpectedTable table, string column, EntityModel source, int ordinal)
    {
        // A persistence written by hand may describe no column (ADR-0029, Decision 3).
        var definition =
            source.ColumnDefinitions.Count > 0
                ? source.ColumnDefinitions[ordinal].For(column, isNullable: false)
                : null;

        table.Add(
            table.Entity,
            new ExpectedColumn(column, definition, ComparesNullability: true),
            ColumnOrigin.Collection
        );
    }
}
