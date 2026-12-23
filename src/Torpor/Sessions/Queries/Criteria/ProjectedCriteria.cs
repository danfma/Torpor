using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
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
    public IList<TRow> List() =>
        QueryRun.Run<IList<TRow>, MaterializedRows<IList<TRow>, CriteriaRows<TRow>>>(
            session.Origin,
            PrepareSelect(),
            new(new(source), CommandBehavior.Default),
            StatementKind.Query
        );

    public ValueTask<IList<TRow>> ListAsync(CancellationToken cancellationToken = default)
    {
        EnsureSelectable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<IList<TRow>>(cancellationToken);
        }

        if (!TryPrepare(statements.Select, out var command, out var failure))
        {
            return ValueTask.FromException<IList<TRow>>(failure);
        }

        return QueryRun.RunAsync<IList<TRow>, MaterializedRows<IList<TRow>, CriteriaRows<TRow>>>(
            session.Origin,
            command,
            new(new(source), CommandBehavior.Default),
            StatementKind.Query,
            cancellationToken
        );
    }

    public TRow? UniqueResult() =>
        QueryRun.Run<TRow?, MaterializedRows<TRow?, UniqueCriteriaRow<TRow>>>(
            session.Origin,
            PrepareSelect(),
            new(new(source), CommandBehavior.Default),
            StatementKind.Query
        );

    public ValueTask<TRow?> UniqueResultAsync(CancellationToken cancellationToken = default)
    {
        EnsureSelectable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<TRow?>(cancellationToken);
        }

        if (!TryPrepare(statements.Select, out var command, out var failure))
        {
            return ValueTask.FromException<TRow?>(failure);
        }

        return QueryRun.RunAsync<TRow?, MaterializedRows<TRow?, UniqueCriteriaRow<TRow>>>(
            session.Origin,
            command,
            new(new(source), CommandBehavior.Default),
            StatementKind.Query,
            cancellationToken
        );
    }

    public long Count()
    {
        CriteriaCommandBuilder.EnsureRunnable(session.Origin);

        return QueryRun.Run<long, MaterializedRows<long, CountRows>>(
            session.Origin,
            Prepare(statements.Count),
            new(new(), CommandBehavior.Default),
            StatementKind.Query
        );
    }

    public ValueTask<long> CountAsync(CancellationToken cancellationToken = default)
    {
        CriteriaCommandBuilder.EnsureRunnable(session.Origin);

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<long>(cancellationToken);
        }

        if (!TryPrepare(statements.Count, out var command, out var failure))
        {
            return ValueTask.FromException<long>(failure);
        }

        return CriteriaCommandBuilder.RunCountAsync(session.Origin, command, cancellationToken);
    }

    private void EnsureSelectable()
    {
        CriteriaCommandBuilder.EnsureRunnable(session.Origin);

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
            session.Origin,
            session.Dialect,
            session.Binder,
            session.Tenant,
            definition,
            shape
        );

    private bool TryPrepare(
        CriteriaCommandShape shape,
        [NotNullWhen(true)] out DbCommand? command,
        [NotNullWhen(false)] out Exception? failure
    ) =>
        CriteriaCommandBuilder.TryPrepare(
            session.Origin,
            session.Dialect,
            session.Binder,
            session.Tenant,
            definition,
            shape,
            out command,
            out failure
        );
}
