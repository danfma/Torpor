using System.Data.Common;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.Writes;

/// <summary>
/// Picks the <see cref="WriteExecution"/> of each flush from the number of writes, whether the
/// user's transaction is active and how the provider batches. Built once per session factory, so
/// the batch support of the driver is checked once, not per flush; immutable and thread-safe.
/// </summary>
/// <remarks>
/// <list type="table">
/// <listheader>
/// <term>Writes</term>
/// <description>Execution</description>
/// </listheader>
/// <item>
/// <term>one, no user transaction</term>
/// <description><see cref="AutocommitStatement"/></description>
/// </item>
/// <item>
/// <term>one, in the user's transaction</term>
/// <description><see cref="StatementsInTransaction"/></description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.None"/></term>
/// <description><see cref="StatementsInTransaction"/></description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.InTransaction"/></term>
/// <description><see cref="BatchInTransaction"/></description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.Atomic"/>, no user transaction</term>
/// <description><see cref="AtomicBatch"/></description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.Atomic"/>, in the user's transaction</term>
/// <description><see cref="BatchInTransaction"/></description>
/// </item>
/// </list>
/// </remarks>
internal sealed class WriteExecutionFactory
{
    private static readonly WriteExecutionFactory PerCommand = new(
        StatementsInTransaction.Instance,
        StatementsInTransaction.Instance
    );

    private static readonly WriteExecutionFactory BatchedInTransaction = new(
        BatchInTransaction.Instance,
        BatchInTransaction.Instance
    );

    private static readonly WriteExecutionFactory AtomicallyBatched = new(
        AtomicBatch.Instance,
        BatchInTransaction.Instance
    );

    private readonly WriteExecution _severalOutsideTransaction;
    private readonly WriteExecution _severalInTransaction;

    private WriteExecutionFactory(
        WriteExecution severalOutsideTransaction,
        WriteExecution severalInTransaction
    )
    {
        _severalOutsideTransaction = severalOutsideTransaction;
        _severalInTransaction = severalInTransaction;
    }

    /// <summary>Picks the execution of one flush.</summary>
    /// <param name="several">Whether the flush has two or more writes.</param>
    /// <param name="inTransaction">Whether the user's transaction is active.</param>
    /// <returns>The execution.</returns>
    public WriteExecution For(bool several, bool inTransaction) =>
        (several, inTransaction) switch
        {
            (false, false) => AutocommitStatement.Instance,
            (false, true) => StatementsInTransaction.Instance,
            (true, false) => _severalOutsideTransaction,
            (true, true) => _severalInTransaction,
        };

    /// <summary>
    /// Builds the factory of a provider. A provider that batches gets batches only if its
    /// connection reports <see cref="DbConnection.CanCreateBatch"/>; otherwise one command per
    /// write.
    /// </summary>
    /// <param name="provider">The provider.</param>
    /// <returns>The factory.</returns>
    public static WriteExecutionFactory Create(DatabaseProvider provider) =>
        EffectiveBatching(provider) switch
        {
            WriteBatching.Atomic => AtomicallyBatched,
            WriteBatching.InTransaction => BatchedInTransaction,
            _ => PerCommand,
        };

    private static WriteBatching EffectiveBatching(DatabaseProvider provider) =>
        provider.WriteBatching != WriteBatching.None && CanCreateBatch(provider.DataSource)
            ? provider.WriteBatching
            : WriteBatching.None;

    /// <summary>
    /// Asks a connection that is created but never opened, so the check sends nothing. Npgsql
    /// answers <see cref="DbConnection.CanCreateBatch"/> on such a connection (the scenarios batch
    /// through it) and the base class answers <see langword="false"/>; other drivers are assumed to
    /// answer from their type too, which is not verified (SqlClient included).
    /// </summary>
    private static bool CanCreateBatch(DbDataSource dataSource)
    {
        using var connection = dataSource.CreateConnection();

        return connection.CanCreateBatch;
    }
}
