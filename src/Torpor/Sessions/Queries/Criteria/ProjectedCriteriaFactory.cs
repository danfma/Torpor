using System;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Makes the projected criteria of both session kinds from a definition (ADR-0041, Decision 5).</summary>
internal static class ProjectedCriteriaFactory
{
    public static IProjectedCriteria<TRow> Of<TEntity, TRow>(
        ProjectingSession session,
        CriteriaDefinition<TEntity> definition,
        Projection<TEntity, TRow> projection
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(projection);

        var statements = definition.Project(
            [(projection.Shape, projection.Column.Ordinal)],
            projection.IsDistinct
        );

        return new ProjectedCriteria<TEntity, TRow>(
            session,
            definition,
            statements,
            new ColumnRowSource<TEntity, TRow>(projection)
        );
    }

    public static IProjectionListCriteria Of<TEntity>(
        ProjectingSession session,
        CriteriaDefinition<TEntity> definition,
        ProjectionList<TEntity> list
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(list);

        var items = list.Items;

        if (items.IsEmpty)
        {
            throw new InvalidOperationException("The projection list has no column: add one.");
        }

        var selected = new (Sql.EntityShape, int)[items.Length];
        var columns = new ProjectedColumn[items.Length];
        var aliases = new string[items.Length];

        for (var i = 0; i < items.Length; i++)
        {
            selected[i] = (items[i].Shape, items[i].Column.Ordinal);
            columns[i] = items[i].Column;
            aliases[i] = items[i].Alias;
        }

        return new ProjectionListCriteria<TEntity>(
            session,
            definition,
            definition.Project(selected, list.IsDistinct),
            columns,
            aliases
        );
    }
}
