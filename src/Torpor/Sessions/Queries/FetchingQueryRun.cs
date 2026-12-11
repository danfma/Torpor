using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>The common entity-query path: plain staging without fetches, call-wide staging with fetches.</summary>
internal static class FetchingQueryRun
{
    public static TResult Run<TEntity, TResult, TMaterializer>(
        IQueryOrigin origin,
        DbCommand command,
        TMaterializer materializer,
        FetchedAssociation[] fetches
    )
        where TEntity : class
        where TMaterializer : struct, IFetchingMaterializer<TResult>
    {
        var staged = EntityQueryRun.Stages(origin);

        materializer.Stage(staged);

        return fetches.Length == 0
            ? EntityQueryRun.Run<TResult, TMaterializer>(origin, command, materializer, staged)
            : QueryRun.Run<TResult, FetchingEntityQuery<TEntity, TResult, TMaterializer>>(
                origin,
                command,
                Statement<TEntity, TResult, TMaterializer>(command, materializer, fetches, staged),
                StatementKind.Query
            );
    }

    public static ValueTask<TResult> RunAsync<TEntity, TResult, TMaterializer>(
        IQueryOrigin origin,
        DbCommand command,
        TMaterializer materializer,
        FetchedAssociation[] fetches,
        CancellationToken cancellationToken
    )
        where TEntity : class
        where TMaterializer : struct, IFetchingMaterializer<TResult>
    {
        var staged = EntityQueryRun.Stages(origin);

        materializer.Stage(staged);

        return fetches.Length == 0
            ? EntityQueryRun.RunAsync<TResult, TMaterializer>(
                origin,
                command,
                materializer,
                staged,
                cancellationToken
            )
            : QueryRun.RunAsync<TResult, FetchingEntityQuery<TEntity, TResult, TMaterializer>>(
                origin,
                command,
                Statement<TEntity, TResult, TMaterializer>(command, materializer, fetches, staged),
                StatementKind.Query,
                cancellationToken
            );
    }

    private static FetchingEntityQuery<TEntity, TResult, TMaterializer> Statement<
        TEntity,
        TResult,
        TMaterializer
    >(DbCommand command, TMaterializer materializer, FetchedAssociation[] fetches, bool staged)
        where TEntity : class
        where TMaterializer : struct, IFetchingMaterializer<TResult>
    {
        try
        {
            return new(materializer, staged ? new CallStaging() : null, fetches);
        }
        catch (Exception)
        {
            command.Dispose();

            throw;
        }
    }
}
