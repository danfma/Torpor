using System;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The criteria of a list of columns, until a transformer says what a row is.</summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
internal sealed class ProjectionListCriteria<TEntity>(
    ProjectingSession session,
    CriteriaDefinition<TEntity> definition,
    ProjectedStatements statements,
    ProjectedColumn[] columns,
    string[] aliases
) : IProjectionListCriteria
    where TEntity : class
{
    public IProjectedCriteria<TResult> SetResultTransformer<TResult>(
        ResultTransformer<TResult> transformer
    )
        where TResult : class
    {
        ArgumentNullException.ThrowIfNull(transformer);

        return new ProjectedCriteria<TEntity, TResult>(
            session,
            definition,
            statements,
            transformer.CreateProjected(session.Catalog.Conversions, columns, aliases)
        );
    }
}
