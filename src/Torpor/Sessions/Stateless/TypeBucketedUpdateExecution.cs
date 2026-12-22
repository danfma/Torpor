using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Executes a stateless <c>UpdateMultiple</c> over several concrete types of a hierarchy (ADR-0034,
/// §3.4), one group per type inside one transaction: a column-array <c>UPDATE</c> for a group of two
/// or more, and otherwise (one row, a type without slices, a driver that rejects them) the
/// statement or batch execution of a transaction. A stale row does not stop the groups after it, so
/// the exception names the lowest stale position of the call.
/// </summary>
internal static class TypeBucketedUpdateExecution
{
    public static void Execute(
        IWriteTarget target,
        WriteExecutionFactory executions,
        DbDataSource dataSource,
        IColumnArrayBinder arrayBinder,
        ITypeBucketedSource source
    )
    {
        target.ImplicitTransaction.EnsureStarted();

        using var buckets = source.PartitionByType();

        while (buckets.MoveNext())
        {
            try
            {
                if (
                    UsesColumnArrays(buckets, dataSource)
                    && ColumnArrayUpdateExecution.TryExecute(
                        target,
                        dataSource,
                        arrayBinder,
                        buckets
                    )
                )
                {
                    continue;
                }

                var writes = new TypeBucketCursor(buckets);

                ExecutionOf(executions, buckets).Execute(target, ref writes, buckets.First);
            }
            catch (StaleObjectStateException) when (buckets.FoundStaleRow)
            {
                // Held back: a later group may have a stale row earlier in the call.
            }
        }

        ThrowFirstStale(source, buckets);
    }

    public static async ValueTask ExecuteAsync(
        IWriteTarget target,
        WriteExecutionFactory executions,
        DbDataSource dataSource,
        IColumnArrayBinder arrayBinder,
        ITypeBucketedSource source,
        CancellationToken cancellationToken
    )
    {
        await target
            .ImplicitTransaction.EnsureStartedAsync(cancellationToken)
            .ConfigureAwait(false);

        using var buckets = source.PartitionByType();

        while (buckets.MoveNext())
        {
            try
            {
                if (
                    UsesColumnArrays(buckets, dataSource)
                    && await ColumnArrayUpdateExecution
                        .TryExecuteAsync(
                            target,
                            dataSource,
                            arrayBinder,
                            buckets,
                            cancellationToken
                        )
                        .ConfigureAwait(false)
                )
                {
                    continue;
                }

                await ExecutionOf(executions, buckets)
                    .ExecuteAsync(
                        target,
                        new TypeBucketCursor(buckets),
                        buckets.First,
                        cancellationToken
                    )
                    .ConfigureAwait(false);
            }
            catch (StaleObjectStateException) when (buckets.FoundStaleRow)
            {
                // Held back: a later group may have a stale row earlier in the call.
            }
        }

        ThrowFirstStale(source, buckets);
    }

    private static bool UsesColumnArrays(TypeBuckets buckets, DbDataSource dataSource) =>
        buckets.Count >= 2 && buckets.CanExecuteColumnArrayUpdate(dataSource);

    private static WriteExecution<TypeBucketCursor> ExecutionOf(
        WriteExecutionFactory executions,
        TypeBuckets buckets
    ) =>
        executions.For<TypeBucketCursor>(
            new FlushProfile(
                Several: buckets.Count > 1,
                InTransaction: true,
                HasCheckedWrite: true,
                ReadsVersions: buckets.ReturnsVersion(WriteKind.Update)
            )
        );

    private static void ThrowFirstStale(ITypeBucketedSource source, TypeBuckets buckets)
    {
        if (buckets.FirstStaleIndex is { } index)
        {
            throw source.StaleAtCallPosition(index);
        }
    }
}
