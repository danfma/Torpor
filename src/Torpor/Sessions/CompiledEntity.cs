using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;

namespace Torpor.Sessions;

/// <summary>
/// One entity as a session factory serves it: its model, the SQL rendered for the factory's
/// provider, and the column maps of its query results. Shared by every session of the factory: the
/// model and the rendered text are immutable, and the caches are thread-safe.
/// </summary>
internal sealed class CompiledEntity
{
    public CompiledEntity(
        EntityModel model,
        EntityStatements statements,
        int flushRank,
        EntityColumnMapCache? columnMaps = null
    )
    {
        Model = model;
        Statements = statements;
        FlushRank = flushRank;
        ColumnMaps = columnMaps ?? new EntityColumnMapCache(model.Shape, model.EntityName);
        CriteriaSource = new(model.Shape, (model as SubclassModel)?.DiscriminatorFilter);
    }

    /// <summary>Gets what the entity's criteria queries read.</summary>
    public CriteriaSource CriteriaSource { get; }

    public EntityModel Model { get; }

    public EntityStatements Statements { get; }

    /// <summary>Gets where the entity type stands in a flush, from the graph of references.</summary>
    public int FlushRank { get; }

    /// <summary>Gets the column maps of the entity's query results, cached by command text.</summary>
    public EntityColumnMapCache ColumnMaps { get; }
}
