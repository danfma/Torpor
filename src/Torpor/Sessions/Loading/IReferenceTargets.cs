using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// What a fetched reference needs of its session (ADR-0022, Decision 4): to read the targets of
/// several keys in one statement, through the tracked entity path, into the call's staging. A port
/// the session's reader implements, like <see cref="ICollectionSource"/> for collections, so loading
/// depends on no query type.
/// </summary>
internal interface IReferenceTargets
{
    /// <summary>Reads the targets of the keys in one statement.</summary>
    /// <typeparam name="TTarget">The target entity.</typeparam>
    /// <typeparam name="TId">The identifier type of the target.</typeparam>
    /// <param name="keys">The distinct keys no tracked target answers; at least one.</param>
    /// <param name="staging">The call's staging outside an explicit transaction; otherwise <see langword="null"/>.</param>
    /// <param name="mode">How the fetch tracks the targets (ADR-0032, Decision 3).</param>
    /// <returns>The rows' entities, in row order; a key with no visible row has none.</returns>
    List<TTarget> Read<TTarget, TId>(IReadOnlyList<TId> keys, CallStaging? staging, ReadMode mode)
        where TTarget : class
        where TId : notnull, IEquatable<TId>;

    /// <summary>Reads the targets asynchronously; see <see cref="Read{TTarget, TId}"/>.</summary>
    ValueTask<List<TTarget>> ReadAsync<TTarget, TId>(
        IReadOnlyList<TId> keys,
        CallStaging? staging,
        ReadMode mode,
        CancellationToken cancellationToken
    )
        where TTarget : class
        where TId : notnull, IEquatable<TId>;
}
