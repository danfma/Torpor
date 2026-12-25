using System;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Collections;

// What the session asks of a bag through the ports it implements explicitly.
internal sealed partial class PersistentBag<T>
    where T : class
{
    object IQueuedRowBag.Owner => _owner;

    Type IQueuedRowBag.ChildType => typeof(T);

    /// <inheritdoc />
    bool IPersistentCollection.Modified => _modified;

    void IPersistentCollection.Initialize() => Initialize();

    async ValueTask IPersistentCollection.InitializeAsync(CancellationToken cancellationToken)
    {
        if (_items is null)
        {
            ThrowIfDetached();
            _loader.EnsurePending(_queued);
            Fill(await _loader.LoadAsync(_owner, cancellationToken).ConfigureAwait(false));
        }
    }

    bool IPersistentCollection.IsLoadedBy(object session) =>
        !_detached && _loader.IsLoadedBy(session);

    void IQueuedRowBag.DetachFromRegistry()
    {
        _detached = true;
        _loader.CreatedJoin?.Forget(this);
    }

    void IPersistentCollection.Accepted() => AcceptFlush();

    /// <summary>
    /// Removes every pre-eviction occurrence of <paramref name="member"/> marked as having a row
    /// from an unloaded queue, updating registration and <see cref="Modified"/> (ADR-0031,
    /// Decision 3).
    /// </summary>
    /// <param name="member">The evicted entity that had a row.</param>
    void IQueuedRowBag.RemoveEvictedWithRow(object member)
    {
        var row = (T)member;

        if (_loader.Join is { } join)
        {
            RemoveEvictedLink(join, row);

            return;
        }

        if (
            _detached
            || _items is not null
            || _queued is not { } queued
            || !queued.RemoveWithRow(row)
        )
        {
            return;
        }

        if (!queued.HasAnyWithRow)
        {
            _loader.UntrackQueuedWithRow(this);
        }

        if (queued.Count == 0)
        {
            _queued = null;
        }

        if (!_holdsDomainMembers && (_queued is null || !_queued.HasAnyPostBaseline))
        {
            _modified = false;
        }
    }
}
