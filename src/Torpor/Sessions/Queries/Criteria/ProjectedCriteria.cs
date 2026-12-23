using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Flushing;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// The projected criteria of both session kinds (ADR-0041, Decision 5): it runs its own statements
/// over <see cref="CriteriaCommandBuilder"/> and reads rows that no tracker knows.
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TRow">What one row is read as.</typeparam>
internal sealed class ProjectedCriteria<TEntity, TRow>(
    ProjectingSession session,
    CriteriaDefinition<TEntity> definition,
    ProjectedStatements statements,
    IRowSource<TRow> source
) : IProjectedCriteria<TRow>
    where TEntity : class
{
    private readonly IQueryOrigin _origin = session.Origin;

    public IList<TRow> List() =>
        QueryRun.Run<IList<TRow>, MaterializedRows<IList<TRow>, ProjectedRows<TRow>>>(
            _origin,
            PrepareSelect(),
            new(new(source), CommandBehavior.Default),
            StatementKind.Query
        );

    public ValueTask<IList<TRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        EnsureSelectable();

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<IList<TRow>>(cancellationToken)
            : QueryRun.RunAsync<IList<TRow>, MaterializedRows<IList<TRow>, ProjectedRows<TRow>>>(
                _origin,
                Prepare(statements.Select),
                new(new(source), CommandBehavior.Default),
                StatementKind.Query,
                cancellationToken
            );
    }

    public TRow? UniqueResult() =>
        QueryRun.Run<TRow?, MaterializedRows<TRow?, UniqueRow<TRow>>>(
            _origin,
            PrepareSelect(),
            new(new(source), CommandBehavior.Default),
            StatementKind.Query
        );

    public ValueTask<TRow?> UniqueResultAsync(CancellationToken cancellationToken = default)
    {
        EnsureSelectable();

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<TRow?>(cancellationToken)
            : QueryRun.RunAsync<TRow?, MaterializedRows<TRow?, UniqueRow<TRow>>>(
                _origin,
                Prepare(statements.Select),
                new(new(source), CommandBehavior.Default),
                StatementKind.Query,
                cancellationToken
            );
    }

    public long Count()
    {
        CriteriaCommandBuilder.EnsureRunnable(_origin);

        return QueryRun.Run<long, MaterializedRows<long, CountRows>>(
            _origin,
            Prepare(statements.Count),
            new(new(), CommandBehavior.Default),
            StatementKind.Query
        );
    }

    public ValueTask<long> CountAsync(CancellationToken cancellationToken = default)
    {
        CriteriaCommandBuilder.EnsureRunnable(_origin);

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<long>(cancellationToken)
            : CriteriaCommandBuilder.RunCountAsync(
                _origin,
                Prepare(statements.Count),
                cancellationToken
            );
    }

    private void EnsureSelectable()
    {
        CriteriaCommandBuilder.EnsureRunnable(_origin);

        if (statements.Refusal is { } refusal)
        {
            throw new InvalidOperationException(refusal);
        }
    }

    private DbCommand PrepareSelect()
    {
        EnsureSelectable();

        return Prepare(statements.Select);
    }

    private DbCommand Prepare(CriteriaCommandShape shape) =>
        CriteriaCommandBuilder.Prepare(
            _origin,
            session.Dialect,
            session.Binder,
            session.Tenant,
            definition,
            shape
        );
}
