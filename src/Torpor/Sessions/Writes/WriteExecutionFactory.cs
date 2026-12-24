using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Threading;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.Writes;

/// <summary>
/// Picks the <see cref="WriteExecution{TWrites}"/> of each flush from its <see cref="FlushProfile"/> and how
/// the provider batches. Memoized per provider instance, so batch support is checked once even
/// when factories or routed sessions share a provider; immutable and thread-safe.
/// </summary>
/// <remarks>
/// A flush that has a write whose affected rows are checked (ADR-0010, Decision 3) must be able to
/// roll back together, so with several writes it is treated as if inside a transaction. A flush
/// with a delete of several links (ADR-0035, Slice 5) is treated so whatever the number of writes.
/// <list type="table">
/// <listheader>
/// <term>Profile</term>
/// <description>Execution</description>
/// </listheader>
/// <item>
/// <term>one write, no transaction</term>
/// <description><see cref="AutocommitStatement{TWrites}"/> (a checked write included: its 0 rows leave nothing to undo)</description>
/// </item>
/// <item>
/// <term>one write, in a transaction</term>
/// <description><see cref="StatementsInTransaction{TWrites}"/></description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.None"/></term>
/// <description><see cref="StatementsInTransaction{TWrites}"/> (whatever else the profile says)</description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.InTransaction"/></term>
/// <description><see cref="BatchInTransaction{TWrites}"/> (whatever else the profile says)</description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.Atomic"/>, no transaction, no checked write</term>
/// <description><see cref="AtomicBatch{TWrites}"/></description>
/// </item>
/// <item>
/// <term>several, <see cref="WriteBatching.Atomic"/>, in a transaction or with a checked write</term>
/// <description><see cref="BatchInTransaction{TWrites}"/></description>
/// </item>
/// </list>
/// </remarks>
internal sealed class WriteExecutionFactory
{
    private static readonly ConditionalWeakTable<DatabaseProvider, ProviderExecutions> Providers =
        new();

    private static readonly WriteExecutionFactory PerCommand = new(
        SeveralWrites.OneCommandEach,
        SeveralWrites.OneCommandEach
    );

    private static readonly WriteExecutionFactory BatchedInTransaction = new(
        SeveralWrites.BatchInTransaction,
        SeveralWrites.BatchInTransaction
    );

    private static readonly WriteExecutionFactory AtomicallyBatched = new(
        SeveralWrites.AtomicBatch,
        SeveralWrites.BatchInTransaction
    );

    private readonly SeveralWrites _outsideTransaction;
    private readonly SeveralWrites _inTransaction;

    private WriteExecutionFactory(SeveralWrites outsideTransaction, SeveralWrites inTransaction)
    {
        _outsideTransaction = outsideTransaction;
        _inTransaction = inTransaction;
    }

    /// <summary>
    /// Gets whether <see cref="FlushProfile.HasCheckedWrite"/> can change the execution: only when
    /// an atomic batch is the pick for several writes outside a transaction. Otherwise the session
    /// need not look ahead for a checked write.
    /// </summary>
    public bool NeedsCheckedWriteLookahead => _outsideTransaction != _inTransaction;

    /// <summary>
    /// Gets whether the provider both enables batching and reports
    /// <see cref="DbConnection.CanCreateBatch"/> on its data source.
    /// </summary>
    public bool BatchesEnabled =>
        _outsideTransaction != SeveralWrites.OneCommandEach
        || _inTransaction != SeveralWrites.OneCommandEach;

    /// <summary>
    /// Picks the execution of one flush: the one the table above names, or, for a flush that reads
    /// the versions its writes return (ADR-0016), its <see cref="WriteExecution{TWrites}.ReadingVersions"/>. The
    /// latter is decided by the session, not by the flush: once the session tracks a type with a
    /// generated version, every flush reads, and a write that returns none still uses <c>ExecuteNonQuery</c>.
    /// </summary>
    /// <typeparam name="TWrites">The cursor of the writes the execution will walk.</typeparam>
    /// <param name="flush">What the flush looks like.</param>
    /// <returns>The execution.</returns>
    public WriteExecution<TWrites> For<TWrites>(FlushProfile flush)
        where TWrites : struct, IPendingWrites
    {
        var pick = Pick<TWrites>(flush);

        return flush.ReadsVersions ? pick.ReadingVersions : pick;
    }

    private WriteExecution<TWrites> Pick<TWrites>(FlushProfile flush)
        where TWrites : struct, IPendingWrites =>
        (flush.Several, flush.InTransaction || flush.HasGroupedDelete) switch
        {
            (false, false) => AutocommitStatement<TWrites>.Instance,
            (false, true) => StatementsInTransaction<TWrites>.Instance,
            (true, true) => Several<TWrites>(_inTransaction),
            (true, false) when flush.HasCheckedWrite => Several<TWrites>(_inTransaction),
            (true, false) => Several<TWrites>(_outsideTransaction),
        };

    private static WriteExecution<TWrites> Several<TWrites>(SeveralWrites several)
        where TWrites : struct, IPendingWrites =>
        several switch
        {
            SeveralWrites.OneCommandEach => StatementsInTransaction<TWrites>.Instance,
            SeveralWrites.BatchInTransaction => BatchInTransaction<TWrites>.Instance,
            SeveralWrites.AtomicBatch => AtomicBatch<TWrites>.Instance,
            _ => throw new ArgumentOutOfRangeException(
                nameof(several),
                several,
                "Unknown way of sending several writes."
            ),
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

    /// <summary>How several writes are sent, which the provider's batching decides.</summary>
    private enum SeveralWrites
    {
        OneCommandEach,
        BatchInTransaction,
        AtomicBatch,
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
