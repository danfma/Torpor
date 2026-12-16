using System;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// Shared criteria execution helpers for both tracked and stateless sessions (ADR-0020, Decision 5;
/// ADR-0033, Decision 5): usability and guard checks, command rendering/binding, and count queries.
/// </summary>
internal static class CriteriaCommandBuilder
{
    public static void EnsureRunnable(IQueryOrigin origin)
    {
        origin.ThrowIfUnusable();
        origin.Connection.Guard.ThrowIfReading();
    }

    public static DbCommand Prepare<TEntity>(
        IQueryOrigin origin,
        ISqlDialect dialect,
        IParameterBinder binder,
        ITenantBinder tenantBinder,
        CriteriaDefinition<TEntity> definition,
        CriteriaCommandShape shape
    )
        where TEntity : class
    {
        origin.Connection.Guard.Enter();

        try
        {
            return origin.Connection.CreatePrepared(
                (dialect, binder, tenantBinder, definition, shape),
                static (command, state) =>
                    Fill(
                        command,
                        state.dialect,
                        state.binder,
                        state.tenantBinder,
                        state.definition,
                        state.shape
                    )
            );
        }
        finally
        {
            origin.Connection.Guard.Exit();
        }
    }

    public static bool TryPrepare<TEntity>(
        IQueryOrigin origin,
        ISqlDialect dialect,
        IParameterBinder binder,
        ITenantBinder tenantBinder,
        CriteriaDefinition<TEntity> definition,
        CriteriaCommandShape shape,
        [NotNullWhen(true)] out DbCommand? command,
        [NotNullWhen(false)] out Exception? failure
    )
        where TEntity : class
    {
        try
        {
            command = Prepare(origin, dialect, binder, tenantBinder, definition, shape);
            failure = null;

            return true;
        }
        catch (Exception exception)
        {
            command = null;
            failure = exception;

            return false;
        }
    }

    public static long Count<TEntity>(
        IQueryOrigin origin,
        ISqlDialect dialect,
        IParameterBinder binder,
        ITenantBinder tenantBinder,
        CriteriaDefinition<TEntity> definition
    )
        where TEntity : class
    {
        EnsureRunnable(origin);

        return QueryRun.Run<long, MaterializedRows<long, CountRows>>(
            origin,
            Prepare(origin, dialect, binder, tenantBinder, definition, definition.Count),
            new(new(), CommandBehavior.Default),
            StatementKind.Query
        );
    }

    public static ValueTask<long> CountAsync<TEntity>(
        IQueryOrigin origin,
        ISqlDialect dialect,
        IParameterBinder binder,
        ITenantBinder tenantBinder,
        CriteriaDefinition<TEntity> definition,
        CancellationToken cancellationToken
    )
        where TEntity : class
    {
        EnsureRunnable(origin);

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<long>(cancellationToken);
        }

        if (
            !TryPrepare(
                origin,
                dialect,
                binder,
                tenantBinder,
                definition,
                definition.Count,
                out var command,
                out var failure
            )
        )
        {
            return ValueTask.FromException<long>(failure!);
        }

        return QueryRun.RunAsync<long, MaterializedRows<long, CountRows>>(
            origin,
            command!,
            new(new(), CommandBehavior.Default),
            StatementKind.Query,
            cancellationToken
        );
    }

    private static void Fill<TEntity>(
        DbCommand command,
        ISqlDialect dialect,
        IParameterBinder binder,
        ITenantBinder tenantBinder,
        CriteriaDefinition<TEntity> definition,
        CriteriaCommandShape shape
    )
        where TEntity : class
    {
        command.CommandText = definition.Render(
            new(
                dialect,
                binder.Placeholders,
                definition.Shape.IsTenantScoped ? definition.Shape : null
            ),
            shape
        );

        var sink = new ParameterSink(command.Parameters, binder);

        definition.BindPredicate(sink);
        tenantBinder.BindTenant(sink);
        shape.Bind(sink);
    }
}
