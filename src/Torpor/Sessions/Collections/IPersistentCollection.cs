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

    /// <summary>Gets whether the collection changed since it was loaded or last flushed.</summary>
    bool Modified { get; }

    /// <summary>Loads the members.</summary>
    void Initialize();

    /// <summary>Loads the members, asynchronously.</summary>
    /// <param name="cancellationToken">Cancels the load.</param>
    ValueTask InitializeAsync(CancellationToken cancellationToken);

    /// <summary>Settles the collection after a successful flush: it is unmodified and its orphans are forgotten.</summary>
    void Accepted();
}
