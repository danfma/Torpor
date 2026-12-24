using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;

namespace Torpor.Sessions.Collections;

/// <summary>What the session asks of a bag through the ports it implements explicitly.</summary>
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

    void IPersistentCollection.Accepted()
    {
        // The unwritten members are the tail of a snapshot, and an unloaded bag keeps nothing else
        // in it: the queue rebuilt below is made of them alone.
        Debug.Assert(
            _unwrittenCount <= (_snapshot?.Length ?? 0)
                && (_items is not null || _unwrittenCount == (_snapshot?.Length ?? 0)),
            "The unwritten members are the tail of the snapshot, and an unloaded bag holds nothing else in it."
        );

        Debug.Assert(
            _queued is null || (_items is null && _queued.Count > 0),
            "Only an unloaded bag holds a non-empty queue."
        );

        _modified = false;

        // A member the session wrote or deleted since is no longer unwritten.
        var unwritten =
            _unwrittenCount > 0 ? BagBaseline<T>.StillUnwritten(Unwritten(), _loader) : null;

        UntrackQueuedWithRow();

        // With Persist, only unwritten additions from a read-only promotion stay queued.
        // Without Persist, untracked additions stay queued until load, while tracked and deleted
        // rows belong to the database query.
        if (_loader.Join is { } join)
        {
            KeepUnlinkedQueued(join);
        }
        else if ((_loader.Cascade & Cascade.Persist) != 0)
        {
            _queued =
                _items is null && unwritten is not null
                    ? new QueuedItems<T>(unwritten, QueuedEntryFlags.None)
                    : null;
        }
        else
        {
            KeepUntrackedQueued();
        }

        if (_loader.KeepsSnapshot && _items is { } items)
        {
            Keep(BagBaseline<T>.Compose(items, unwritten), unwritten);
        }
        else if (_unwrittenCount > 0)
        {
            Keep(unwritten, unwritten);
        }
    }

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
