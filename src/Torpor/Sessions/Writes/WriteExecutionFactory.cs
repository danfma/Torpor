using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.Writes;

/// <summary>
/// Picks the <see cref="WriteExecution"/> of each flush from its <see cref="FlushProfile"/> and how
/// the provider batches. Memoized per provider instance, so batch support is checked once even
/// when factories or routed sessions share a provider; immutable and thread-safe.
/// </summary>
/// <remarks>
/// A flush that has a write whose affected rows are checked (ADR-0010, Decision 3) must be able to
/// roll back together, so with several writes it is treated as if inside a transaction.
/// <list type="table">
/// <listheader>
/// <term>Profile</term>
/// <description>Execution</description>
/// </listheader>
/// <item>
/// <term>one write, no transaction</term>
/// <description><see cref="AutocommitStatement"/> (a checked write included: its 0 rows leave nothing to undo)</description>
/// </item>
/// <item>
/// <term>one write, in a transaction</term>
/// <description><see cref="StatementsInTransaction"/></description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.None"/></term>
/// <description><see cref="StatementsInTransaction"/> (whatever else the profile says)</description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.InTransaction"/></term>
/// <description><see cref="BatchInTransaction"/> (whatever else the profile says)</description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.Atomic"/>, no transaction, no checked write</term>
/// <description><see cref="AtomicBatch"/></description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.Atomic"/>, in a transaction or with a checked write</term>
/// <description><see cref="BatchInTransaction"/></description>
/// </item>
/// </list>
/// </remarks>
internal sealed class WriteExecutionFactory
{
    private static readonly ConditionalWeakTable<DatabaseProvider, ProviderExecutions> Providers =
        new();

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

    /// <summary>
    /// Gets whether <see cref="FlushProfile.HasCheckedWrite"/> can change the execution: only when
    /// an atomic batch is the pick for several writes outside a transaction. Otherwise the session
    /// need not look ahead for a checked write.
    /// </summary>
    public bool NeedsCheckedWriteLookahead =>
        !ReferenceEquals(_severalOutsideTransaction, _severalInTransaction);

    /// <summary>
    /// Picks the execution of one flush: the one the table above names, or, for a flush that reads
    /// the versions its writes return (ADR-0015), its <see cref="WriteExecution.ReadingVersions"/>. The
    /// latter is decided by the session, not by the flush: once the session tracks a type with a
    /// generated version, every flush reads, and a write that returns none still uses <c>ExecuteNonQuery</c>.
    /// </summary>
    /// <param name="flush">What the flush looks like.</param>
    /// <returns>The execution.</returns>
    public WriteExecution For(FlushProfile flush)
    {
        var pick = Pick(flush);

        return flush.ReadsVersions ? pick.ReadingVersions : pick;
    }

    private WriteExecution Pick(FlushProfile flush) =>
        (flush.Several, flush.InTransaction) switch
        {
            (false, false) => AutocommitStatement.Instance,
            (false, true) => StatementsInTransaction.Instance,
            (true, true) => _severalInTransaction,
            (true, false) when flush.HasCheckedWrite => _severalInTransaction,
            (true, false) => _severalOutsideTransaction,
        };

    /// <summary>
    /// Builds the factory of a provider. A provider that batches gets batches only if its
    /// connection reports <see cref="DbConnection.CanCreateBatch"/>; otherwise one command per
    /// write.
    /// </summary>
    /// <param name="provider">The provider.</param>
    /// <returns>The factory.</returns>
    public static WriteExecutionFactory Create(DatabaseProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        // Routing reuses provider instances across sessions and asks on every routed opening.
        // Retain only successful probes, and serialize first use so concurrent opens do not
        // duplicate a successful capability probe; later calls read the published value without
        // the lock. The weak key does not keep an evicted route's provider alive.
        return Providers.GetValue(provider, static _ => new()).For(provider);
    }

    private static WriteExecutionFactory Build(DatabaseProvider provider) =>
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

    private sealed class ProviderExecutions
    {
        private readonly Lock _sync = new();
        private WriteExecutionFactory? _value;

        /// <summary>
        /// Reads the published build without the lock, which only first use takes: routed
        /// sessions ask on every opening.
        /// </summary>
        public WriteExecutionFactory For(DatabaseProvider provider) =>
            Volatile.Read(ref _value) ?? BuildOnce(provider);

        private WriteExecutionFactory BuildOnce(DatabaseProvider provider)
        {
            lock (_sync)
            {
                return _value ?? Publish(Build(provider));
            }
        }

        private WriteExecutionFactory Publish(WriteExecutionFactory built)
        {
            Volatile.Write(ref _value, built);

            return built;
        }
    }
}
