using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Collections;

/// <summary>
/// What the session knows of a persistent collection without naming its element type: whether it
/// is loaded, how to load it, and how it settles after a flush.
/// </summary>
internal interface IPersistentCollection
{
    /// <summary>Gets whether the members are in memory.</summary>
    bool IsInitialized { get; }

    /// <summary>
    /// Gets whether the session evicted the collection's owner or cleared (ADR-0031): the collection
    /// never loads or settles through it again.
    /// </summary>
    bool IsDetached { get; }

    /// <summary>Gets whether the collection changed since it was loaded or last flushed.</summary>
    bool Modified { get; }

    /// <summary>Gets or sets whether the cascade pass in progress already visited the collection, so it is listed once.</summary>
    bool Touched { get; set; }

    /// <summary>Tells whether the collection loads through <paramref name="session"/>, the session that must initialize it.</summary>
    /// <param name="session">The session.</param>
    /// <returns><see langword="true"/> when the session loaded the collection or took it over.</returns>
    bool IsLoadedBy(object session);

    /// <summary>Loads the members.</summary>
    void Initialize();

    /// <summary>Loads the members, asynchronously.</summary>
    /// <param name="cancellationToken">Cancels the load.</param>
    ValueTask InitializeAsync(CancellationToken cancellationToken);

    /// <summary>Records any queued members the session is already deleting during this flush.</summary>
    /// <param name="removed">Set collecting queued instances whose current standing is removed.</param>
    void RecordRemovedQueued(HashSet<object> removed);

    /// <summary>Settles the collection after a successful flush: it is unmodified and its orphans are forgotten.</summary>
    /// <param name="removed">Queued members that were deleted during the flush before trackers forgot them.</param>
    void Accepted(HashSet<object>? removed = null);
}
