using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The persistent collection Torpor puts in a mapped <c>IList&lt;T&gt;</c> field (ADR-0009,
/// Decision 2), named as NHibernate's bag: unordered, duplicates not prevented, no index. Loaded
/// from a row it is <b>uninitialized</b> and loads its members on the first read; <c>Add</c> to an
/// uninitialized bag is queued without loading. Added with its owner it wraps the list the domain
/// holds and never loads. Generated persistence creates it; the domain only sees an
/// <see cref="IList{T}"/>.
/// </summary>
/// <remarks>Not thread-safe, like the session that loads it.</remarks>
/// <typeparam name="T">The member entity.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
internal sealed partial class PersistentBag<T> : IList<T>, IPersistentCollection, IQueuedRowBag<T>
    where T : class
{
    private readonly object _owner;
    private readonly CollectionLoader<T> _loader;

    private IList<T>? _items;
    private QueuedItems? _queued;
    private T[]? _snapshot;
    private bool _modified;
    private bool _holdsDomainMembers;
    private bool _detached;

    // How many members at the end of the snapshot are unwritten: added while the owner was
    // read-only and not tracked by the session when it was promoted (ADR-0032, Decision 5). The
    // rest of the snapshot, the seen members, is what the database is known to hold. An unwritten
    // member is part of the bag but no row holds it, so no cascade admits it and removing it
    // changes nothing to write. Read only through Snapshot and Unwritten. A count in the slot the
    // flag took, so the bag keeps its size; a bag that keeps no snapshot of its own, or is not
    // loaded, holds only the unwritten members in it.
    private int _unwrittenCount;

    internal PersistentBag(object owner, CollectionLoader<T> loader, IList<T>? items, bool modified)
    {
        _owner = owner;
        _loader = loader;
        _items = items;
        _modified = modified;
    }

    /// <summary>Gets the entity that owns the bag.</summary>
    internal object Owner => _owner;

    object IQueuedRowBag.Owner => _owner;

    Type IQueuedRowBag.ChildType => typeof(T);

    /// <summary>Gets the loader of the session the bag belongs to: a bag loads through one session only.</summary>
    internal CollectionLoader<T> Loader => _loader;

    /// <summary>Gets whether the members are in memory: <see langword="false"/> until the first read loads them.</summary>
    public bool IsInitialized => _items is not null;

    /// <inheritdoc />
    public bool IsDetached => _detached;

    /// <inheritdoc />
    bool IPersistentCollection.Modified => _modified;

    /// <summary>Gets whether the bag changed since it was loaded or last flushed.</summary>
    internal bool Modified => _modified;

    /// <inheritdoc />
    public bool Touched { get; set; }

    /// <summary>
    /// Gets the members the cascade looks at: all of them when loaded, the queued additions when
    /// not; <see langword="null"/> when there are none.
    /// </summary>
    internal IList<T>? Members => _items ?? _queued;

    /// <summary>Gets whether the bag holds members no row holds, which the owner's promotion found in it.</summary>
    internal bool HoldsUnwritten => _unwrittenCount > 0;

    /// <summary>Gets whether the bag is unloaded and holds queued additions.</summary>
    internal bool HasQueued => _queued is not null;

    /// <summary>Gets whether an unmodified bag still holds unwritten members or queued additions to settle at flush end.</summary>
    internal bool NeedsSettling => _unwrittenCount > 0 || _queued is not null;

    /// <inheritdoc />
    public int Count => Loaded().Count;

    /// <inheritdoc />
    public bool IsReadOnly => _loader.IsReadOnly;

    /// <inheritdoc />
    public T this[int index]
    {
        get => Loaded()[index];
        set
        {
            var items = Writable();
            var replaced = items[index];

            items[index] = value;
            SettleDeparture(items, replaced);
            Arrived(value);
            _modified = true;
        }
    }

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator() => Loaded().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <inheritdoc />
    public bool Contains(T item) => Loaded().Contains(item);

    /// <inheritdoc />
    public int IndexOf(T item) => Loaded().IndexOf(item);

    /// <inheritdoc />
    public void CopyTo(T[] array, int arrayIndex) => Loaded().CopyTo(array, arrayIndex);

    /// <summary>
    /// Adds a member. An uninitialized bag queues it without loading, as NHibernate's does for an
    /// inverse bag, so appending to a loaded owner never selects all its members.
    /// </summary>
    /// <param name="item">The member.</param>
    /// <exception cref="LazyInitializationException">The bag is uninitialized and its session is disposed or stateless.</exception>
    /// <exception cref="NotSupportedException">The bag is read-only (for example, fetched by a stateless session).</exception>
    public void Add(T item)
    {
        if (_items is { } items)
        {
            _loader.ThrowIfReadOnly(_owner);
            items.Add(item);
            _modified = true;
            Arrived(item);

            return;
        }

        ThrowIfCannotLoad();

        // An unloaded read-only bag would queue a member nothing writes.
        _loader.ThrowIfReadOnly(_owner);

        var withRow = HasRow(item);

        (_queued ??= new QueuedItems()).AddEntry(item, withRow, postBaseline: true);
        _modified = true;
        Arrived(item);

        // An owning many-to-many drops the link of a new target that is evicted, so it is found too.
        if (FoundByEviction(withRow))
        {
            _loader.TrackQueuedWithRow(this);
        }
    }

    /// <inheritdoc />
    public void Insert(int index, T item)
    {
        var items = Writable();

        items.Insert(index, item);
        Arrived(item);
        _modified = true;
    }

    /// <inheritdoc />
    public bool Remove(T item)
    {
        var items = Writable();
        var index = items.IndexOf(item);

        if (index < 0)
        {
            return false;
        }

        // The instance that leaves is the first one equal to the argument, which an entity that
        // overrides Equals need not be the argument itself.
        var removed = items[index];

        items.RemoveAt(index);
        Removed(items, removed);

        return true;
    }

    /// <inheritdoc />
    public void RemoveAt(int index)
    {
        var items = Writable();
        var item = items[index];

        items.RemoveAt(index);
        Removed(items, item);
    }

    /// <inheritdoc />
    public void Clear()
    {
        var items = Writable();

        // An owning many-to-many keeps its marks by identifier, so each member leaves by itself.
        if (_unwrittenCount == 0 && _loader.CreatedJoin is null)
        {
            items.Clear();
            _modified = true;

            return;
        }

        for (var index = items.Count - 1; index >= 0; index--)
        {
            var item = items[index];

            items.RemoveAt(index);
            Removed(items, item);
        }
    }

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

    /// <summary>
    /// Gets the members the bag held when it was loaded or last flushed, to find orphans: the ones
    /// the database is known to hold, without the unwritten ones.
    /// </summary>
    /// <returns>The seen members; empty when the bag keeps none.</returns>
    internal ReadOnlySpan<T> Snapshot() =>
        _snapshot is { } all ? all.AsSpan(0, all.Length - _unwrittenCount) : default;

    /// <summary>Gets the members no row holds, which the owner's promotion found in the bag.</summary>
    internal ReadOnlySpan<T> Unwritten() =>
        _snapshot is { } all ? all.AsSpan(all.Length - _unwrittenCount) : default;

    bool IPersistentCollection.IsLoadedBy(object session) =>
        !_detached && _loader.IsLoadedBy(session);

    /// <summary>
    /// Marks a loaded many-to-many bag whose rows a flush of another list of its owner changed, so
    /// assigning it back is a change.
    /// </summary>
    internal void MarkSuperseded()
    {
        if (!_detached)
        {
            _modified = true;
        }
    }

    /// <summary>
    /// Detaches the bag from its session, whose owner it evicted or which cleared (ADR-0031,
    /// Decision 2, item 3): an initialized bag keeps its members as an ordinary list; an
    /// uninitialized one throws <see cref="LazyInitializationException"/> when read or added to.
    /// </summary>
    internal void Detach()
    {
        if (_detached)
        {
            return;
        }

        _detached = true;
        UntrackQueuedWithRow();
        _loader.CreatedJoin?.Forget(this);
    }

    void IQueuedRowBag.DetachFromRegistry()
    {
        _detached = true;
        _loader.CreatedJoin?.Forget(this);
    }

    private void UntrackQueuedWithRow()
    {
        if (FoundByEviction(_queued is { HasAnyWithRow: true }))
        {
            _loader.UntrackQueuedWithRow(this);
        }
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
        var unwritten = _unwrittenCount > 0 ? StillUnwritten() : null;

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
                    ? new QueuedItems(unwritten, QueuedEntryFlags.None)
                    : null;
        }
        else
        {
            KeepUntrackedQueued();
        }

        if (_loader.KeepsSnapshot && _items is { } items)
        {
            Keep(Baseline(items, unwritten), unwritten);
        }
        else if (_unwrittenCount > 0)
        {
            Keep(unwritten, unwritten);
        }
    }

    /// <summary>
    /// Keeps in the queue only the untracked, non-deleted members in order so a later load reads
    /// tracked rows from the database.
    /// </summary>
    private void KeepUntrackedQueued()
    {
        if (_queued is not { } queued)
        {
            return;
        }

        queued.KeepOnlyUntracked(_loader);

        if (queued.Count == 0)
        {
            _queued = null;
        }
    }

    /// <summary>
    /// Takes the current membership as the one the bag was read with, for an owner promoted from
    /// read-only (ADR-0032, Decision 5): the bag is unmodified, and the members it holds are its
    /// snapshot, so a member removed while the owner was read-only is no orphan. A member added
    /// while the owner was read-only that no row holds is <b>unwritten</b>: a member the session does
    /// not track, or tracks as new, that the snapshot did not hold already. It stays in the bag
    /// (queued while the bag is unloaded, so the collection still holds it when it loads), but no
    /// later change admits it, and removing it changes nothing to write, so a later change writes
    /// only itself. The session writes a member it tracks as new on its own, and the flush that
    /// does so makes it a member of the snapshot.
    /// </summary>
    internal void Rebaseline()
    {
        if (!_modified || _detached)
        {
            return;
        }

        _modified = false;

        if (_loader.Join is { } owning)
        {
            RebaselineLinks(owning);

            return;
        }

        if (_items is null && _queued is { } queued)
        {
            if (queued.MarkBaseline(_loader))
            {
                _loader.TrackQueuedWithRow(this);
            }
            else
            {
                _loader.UntrackQueuedWithRow(this);
            }
        }

        var members = Members;
        var unwritten = WithoutRow(members);

        // An unloaded bag has no seen members before it loads, and one that keeps no snapshot keeps
        // none: either holds the unwritten members alone.
        if (_loader.KeepsSnapshot && _items is { } items)
        {
            Keep(Baseline(items, unwritten), unwritten);
        }
        else
        {
            Keep(unwritten, unwritten);
        }
    }

    /// <summary>
    /// Tells whether a member is one a promotion took as part of the baseline although no row holds
    /// it (see <see cref="Rebaseline"/>): the cascade does not admit it. A member the session
    /// tracks as new is unwritten too, but the session inserts it by itself.
    /// </summary>
    /// <param name="member">A member the bag holds.</param>
    /// <returns><see langword="true"/> if the member is unwritten.</returns>
    internal bool IsUnwritten(T member) =>
        _loader.CreatedJoin is { } join
            ? join.IsUnwritten(this, member)
            : _unwrittenCount > 0 && HoldsInstance(Unwritten(), member);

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

    private bool HasRow(T? item) => item is not null && IsRowStanding(_loader.StandingOf(item));

    /// <summary>
    /// Records the removal of a member: a change of the membership, unless no row held the member
    /// (see <see cref="SettleDeparture"/>).
    /// </summary>
    private void Removed(IList<T> items, T item)
    {
        if (!SettleDeparture(items, item))
        {
            _modified = true;
        }
    }

    /// <summary>
    /// Settles an unwritten member that left a position of the bag. While the bag holds another
    /// occurrence of the instance, it stays unwritten and its leaving is no change, unless a flush
    /// wrote it since and it has a row: its position changed, not its state. Once
    /// the last occurrence is gone it leaves the baseline, and what the session did to it decides
    /// whether a row holds it: one that is untracked, or tracked as new, has no row, so adding it
    /// again is a change, and a pending insert of it stands; one the session inserted has a row,
    /// so it joins the seen members and its removal is an orphan and a change of the membership.
    /// </summary>
    /// <returns><see langword="true"/> if no row held the member: its leaving is no change.</returns>
    private bool SettleDeparture(IList<T> items, T item)
    {
        if (_loader.CreatedJoin is { } join)
        {
            return item is not null && join.Departed(this, item);
        }

        if (!IsUnwritten(item))
        {
            return false;
        }

        var hasRow = HasRow(item);

        if (ContainsInstance(items, item))
        {
            return !hasRow;
        }

        var remaining = Without(Unwritten(), item);
        var seen = Snapshot();
        ReadOnlySpan<T> tail = remaining;

        // Only a bag that keeps its seen members has an orphan to find: the member now has a row, and
        // is in them already when the rows loaded after its insert held it.
        var joinsSeen = hasRow && _loader.KeepsSnapshot && !HoldsInstance(seen, item);

        Keep(joinsSeen ? [.. seen, item, .. tail] : [.. seen, .. tail], remaining);

        return !hasRow;
    }

    /// <summary>Takes the snapshot, whose tail is <paramref name="unwritten"/>, if there are such members.</summary>
    private void Keep(T[]? snapshot, T[]? unwritten)
    {
        _snapshot = snapshot;
        _unwrittenCount = unwritten?.Length ?? 0;
    }

    /// <summary>The unwritten members the session still does not write, in order; <see langword="null"/> when none.</summary>
    private T[]? StillUnwritten()
    {
        List<T>? kept = null;

        foreach (var member in Unwritten())
        {
            if (member is not null && _loader.StandingOf(member) is EntityStanding.Untracked)
            {
                (kept ??= []).Add(member);
            }
        }

        return kept?.ToArray();
    }

    /// <summary>
    /// The snapshot of a loaded bag: its members the database holds, then <paramref name="unwritten"/>.
    /// </summary>
    private static T[] Baseline(IList<T> items, T[]? unwritten)
    {
        if (unwritten is null)
        {
            return Copy(items);
        }

        var baseline = new List<T>(items.Count);

        foreach (var item in items)
        {
            if (!HoldsInstance(unwritten, item))
            {
                baseline.Add(item);
            }
        }

        baseline.AddRange(unwritten);

        return baseline.ToArray();
    }

    /// <summary>
    /// The members of <paramref name="members"/> that no row holds: not in the snapshot already, and
    /// untracked or tracked as new by the session; <see langword="null"/> when none.
    /// </summary>
    private T[]? WithoutRow(IList<T>? members)
    {
        if (members is null)
        {
            return null;
        }

        List<T>? withoutRow = null;

        foreach (var member in members)
        {
            if (member is null)
            {
                continue;
            }

            var standing = _loader.StandingOf(member);

            if (
                standing is EntityStanding.Untracked or EntityStanding.New
                && !HoldsInstance(Snapshot(), member)
            )
            {
                (withoutRow ??= []).Add(member);
            }
        }

        return withoutRow?.ToArray();
    }

    // A read-only bag refuses a change before it loads: a refusal is no reason to send a select.
    private IList<T> Writable()
    {
        if (_items is null)
        {
            ThrowIfCannotLoad();
            _loader.ThrowIfReadOnly(_owner);
        }

        var items = Loaded();

        _loader.ThrowIfReadOnly(_owner);

        return items;
    }

    private IList<T> Loaded()
    {
        if (_items is null)
        {
            Initialize();
        }

        return _items!;
    }

    private void Initialize()
    {
        if (_items is null)
        {
            ThrowIfDetached();
            _loader.EnsurePending(_queued);
            Fill(_loader.Load(_owner));
        }
    }

    /// <summary>Refuses a load, or an addition queued for one, once the session is gone or let the bag go.</summary>
    private void ThrowIfCannotLoad()
    {
        ThrowIfDetached();
        _loader.ThrowIfDisconnected(_owner);
    }

    private void ThrowIfDetached()
    {
        if (_detached)
        {
            throw _loader.Evicted(_owner);
        }
    }

    /// <summary>
    /// Fills a bag a batch or a fetch loaded for it; a bag that is initialized already is left as it
    /// is. The bag becomes the owner of <paramref name="rows"/>.
    /// </summary>
    internal void FillLoaded(List<T> rows)
    {
        if (_items is null)
        {
            Fill(rows);
        }
    }

    /// <summary>Verifies the tenant ownership of the members queued while the bag was unloaded.</summary>
    internal void EnsureQueuedPending() => _loader.EnsurePending(_queued);

    /// <summary>
    /// Takes the loaded rows, then the additions queued while unloaded that the rows do not hold. The
    /// list of rows becomes the bag's own, not copied: <see cref="CollectionLoader{TChild}.Load"/> and
    /// its callers hand each bag a list nothing else keeps.
    /// </summary>
    private void Fill(List<T> rows)
    {
        // Before anything changes: it refuses a load that would hide a link still to be written.
        _loader.Join?.Filling(this, rows);
        _loader.LinkLoaded(rows, _owner);

        // The unwritten members queued before the load stay unwritten, unless the rows hold them now:
        // the session wrote them since.
        var unwritten = _unwrittenCount > 0 ? NotIn(Unwritten(), rows) : null;

        if (_loader.KeepsSnapshot)
        {
            Keep(unwritten is null ? Copy(rows) : [.. rows, .. unwritten], unwritten);
        }
        else if (_unwrittenCount > 0)
        {
            Keep(unwritten, unwritten);
        }

        if (_queued is { } queued)
        {
            UntrackQueuedWithRow();

            foreach (var added in queued)
            {
                // A link is its target's identifier: the row may be another instance of it.
                if (
                    !(
                        _loader.Join is { } join
                            ? join.Holds(rows, added)
                            : ContainsInstance(rows, added)
                    )
                )
                {
                    rows.Add(added);
                }
            }

            _queued = null;
        }

        _items = rows;
    }

    /// <summary>
    /// Gives the same members to a bag of another session: uninitialized stays so, and a loaded
    /// read-only bag leaves modified with no snapshot so it never enters a snapshot-keeping loader
    /// as unmodified and snapshot-less (ADR-0033, Decision 5).
    /// </summary>
    private PersistentBag<T> Rebound(CollectionLoader<T> loader, bool forcePostBaseline)
    {
        Debug.Assert(
            !_loader.IsReadOnly || _snapshot is null,
            "A read-only bag never keeps a snapshot (ADR-0033, Decision 5)."
        );

        var fromLoadedReadOnly = _items is not null && _loader.IsReadOnly;
        // A join loader knows no rows of a list it takes over, so a loaded one replaces the links.
        var takenOverForJoin = _items is not null && loader.WritesJoin;
        var modified = forcePostBaseline || fromLoadedReadOnly || takenOverForJoin || _modified;

        var rebound = new PersistentBag<T>(
            _owner,
            loader,
            _items is null ? null : new List<T>(_items),
            modified
        )
        {
            _snapshot = fromLoadedReadOnly ? null : _snapshot,
            _unwrittenCount = fromLoadedReadOnly ? 0 : _unwrittenCount,
            _holdsDomainMembers = _holdsDomainMembers,
        };

        if (_queued is { } queued)
        {
            var evaluateRows = _items is null && !_holdsDomainMembers;
            var cloned = queued.CloneForRebound(
                evaluateRows ? loader : null,
                forcePostBaseline,
                out var promotedWithRow
            );

            rebound._queued = cloned;

            if (!forcePostBaseline && promotedWithRow is not null && rebound._unwrittenCount > 0)
            {
                rebound.DropFromUnwritten(promotedWithRow);
            }

            if (cloned.HasAnyWithRow || loader.WritesJoin)
            {
                loader.TrackQueuedWithRow(rebound);
            }
        }

        return rebound;
    }

    private void DropFromUnwritten(List<T> promotedWithRow)
    {
        List<T>? remaining = null;

        foreach (var member in Unwritten())
        {
            if (!ContainsInstance(promotedWithRow, member))
            {
                (remaining ??= []).Add(member);
            }
        }

        var kept = remaining?.ToArray();

        Debug.Assert(
            Snapshot().IsEmpty,
            "An unloaded bag holds only unwritten members in its snapshot."
        );

        Keep(kept, kept);
    }

    /// <summary>
    /// Makes the field the owner's own bag of this session: a field that already is stays; the bag
    /// of another owner is refused (NHibernate: "shared references to a collection"); the bag of
    /// another session, which the entity met through <c>Add</c> or <c>Delete</c>, is replaced by
    /// one of this session over the same members; any other list is wrapped, a
    /// <see langword="null"/> one replaced by an empty bag.
    /// </summary>
    /// <param name="field">The collection field.</param>
    /// <param name="owner">The entity that owns the field.</param>
    /// <param name="loader">The session's loader of the collection edge.</param>
    /// <returns>The bag the field holds afterwards.</returns>
    internal static PersistentBag<T> Adopt(
        ref IList<T> field,
        object owner,
        CollectionLoader<T> loader
    ) =>
        Reuse(ref field, owner, loader, forcePostBaseline: false) ?? Wrap(ref field, owner, loader);

    private static PersistentBag<T> Wrap(
        ref IList<T> field,
        object owner,
        CollectionLoader<T> loader
    )
    {
        var wrapped = new PersistentBag<T>(owner, loader, field ?? new List<T>(), modified: true);

        field = wrapped;

        return wrapped;
    }

    /// <summary>
    /// <see cref="Adopt"/> for an entity the user <c>Add</c>s. A bag that the delete of the same
    /// instance made uninitialized, holding the domain's own members, becomes the initialized
    /// wrapper of those members again, as <see cref="Adopt"/> would have made it: an entity that is
    /// new has no rows to load. The bag of another session, or one this session detached when it
    /// evicted the owner (ADR-0031), is, like a plain list, modified, so the cascade persists its
    /// members, and loses the snapshot of rows that were seen, for an added owner has no rows to
    /// orphan.
    /// </summary>
    /// <param name="field">The collection field.</param>
    /// <param name="owner">The entity that owns the field.</param>
    /// <param name="loader">The session's loader of the collection edge.</param>
    /// <returns>The bag the field holds afterwards.</returns>
    internal static PersistentBag<T> AdoptAdded(
        ref IList<T> field,
        object owner,
        CollectionLoader<T> loader
    )
    {
        var foreign =
            field is PersistentBag<T> other
            && (!ReferenceEquals(other._loader, loader) || other._detached);

        var bag = Reuse(ref field, owner, loader, forcePostBaseline: foreign)
            ?? Wrap(ref field, owner, loader);

        if (foreign)
        {
            bag._modified = true;
            bag._snapshot = null;
            bag._unwrittenCount = 0;
        }

        if (bag is { _items: null, _holdsDomainMembers: true })
        {
            bag.UntrackQueuedWithRow();
            bag._items = new List<T>(bag._queued ?? (IEnumerable<T>)[]);
            bag._queued = null;
            bag._holdsDomainMembers = false;
            bag._modified = true;
        }

        return bag;
    }

    /// <summary>
    /// Makes the field the bag of an instance this session never loaded and is deleting, for the
    /// delete cascade. It is <b>uninitialized</b>, so the cascade loads the children the database
    /// holds by the owner's key, whatever the domain's list held; the members the list held are
    /// queued, and the session tracks none of them as loaded, so none is deleted. The bag of
    /// another session is taken over the same way, an uninitialized one with its state.
    /// </summary>
    /// <param name="field">The collection field.</param>
    /// <param name="owner">The entity that owns the field.</param>
    /// <param name="loader">The session's loader of the collection edge.</param>
    /// <returns>The bag the field holds afterwards.</returns>
    internal static PersistentBag<T> AdoptUnseen(
        ref IList<T> field,
        object owner,
        CollectionLoader<T> loader
    )
    {
        if (field is PersistentBag<T> { IsInitialized: true } foreign)
        {
            ThrowIfSharedWith(foreign, owner, loader);

            field = new List<T>(foreign._items!);
        }

        if (Reuse(ref field, owner, loader, forcePostBaseline: false) is { } reused)
        {
            return reused;
        }

        var unseen = new PersistentBag<T>(owner, loader, items: null, modified: true)
        {
            _holdsDomainMembers = true,
        };

        if (field is { Count: > 0 })
        {
            unseen._queued = new QueuedItems(field);
        }

        field = unseen;

        return unseen;
    }

    /// <summary>
    /// The field's bag when it can be kept: the owner's own, or that of another session, or a
    /// detached one of this session (ADR-0031), over the same members; none when the field holds a
    /// plain list.
    /// </summary>
    private static PersistentBag<T>? Reuse(
        ref IList<T> field,
        object owner,
        CollectionLoader<T> loader,
        bool forcePostBaseline
    )
    {
        switch (field)
        {
            case PersistentBag<T> other when CollectionField.IsShared(other, owner):
                throw SharedCollection(other, owner, loader);
            case PersistentBag<T> own when ReferenceEquals(own._loader, loader) && !own._detached:
                return own;
            case PersistentBag<T> foreign:
                var rebound = foreign.Rebound(loader, forcePostBaseline);

                field = rebound;

                return rebound;
            default:
                return null;
        }
    }

    /// <summary>Refuses the field when it holds the bag of another owner; changes nothing.</summary>
    internal static void EnsureNotShared(IList<T> field, object owner, CollectionLoader<T> loader)
    {
        if (field is PersistentBag<T> bag)
        {
            ThrowIfSharedWith(bag, owner, loader);
        }
    }

    private static void ThrowIfSharedWith(
        PersistentBag<T> bag,
        object owner,
        CollectionLoader<T> loader
    )
    {
        if (!ReferenceEquals(bag._owner, owner))
        {
            throw SharedCollection(bag, owner, loader);
        }
    }

    private static bool HoldsInstance(ReadOnlySpan<T> items, T candidate)
    {
        foreach (var item in items)
        {
            if (ReferenceEquals(item, candidate))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The members of <paramref name="items"/> that are not <paramref name="removed"/>; <see langword="null"/> when none.</summary>
    private static T[]? Without(ReadOnlySpan<T> items, T removed)
    {
        var kept = items.Length;

        foreach (var item in items)
        {
            if (ReferenceEquals(item, removed))
            {
                kept--;
            }
        }

        if (kept == 0)
        {
            return null;
        }

        var copy = new T[kept];
        var position = 0;

        foreach (var item in items)
        {
            if (!ReferenceEquals(item, removed))
            {
                copy[position++] = item;
            }
        }

        return copy;
    }

    /// <summary>The members of <paramref name="members"/> that <paramref name="rows"/> does not hold; <see langword="null"/> when none.</summary>
    private static T[]? NotIn(ReadOnlySpan<T> members, IList<T> rows)
    {
        List<T>? absent = null;

        foreach (var member in members)
        {
            if (!ContainsInstance(rows, member))
            {
                (absent ??= []).Add(member);
            }
        }

        return absent?.ToArray();
    }

    private static bool ContainsInstance(IList<T> items, T candidate)
    {
        foreach (var item in items)
        {
            if (ReferenceEquals(item, candidate))
            {
                return true;
            }
        }

        return false;
    }

    private static T[] Copy(ICollection<T> source)
    {
        // An empty collection, the usual one of a new owner, shares the empty array instead of
        // allocating a zero-length one per accepted owner.
        if (source.Count == 0)
        {
            return [];
        }

        var copy = new T[source.Count];

        source.CopyTo(copy, 0);

        return copy;
    }

    private static bool IsRowStanding(EntityStanding standing) =>
        standing is EntityStanding.Loaded or EntityStanding.Removed;

    internal static InvalidOperationException SharedCollection(
        PersistentBag<T> other,
        object owner,
        CollectionLoader<T> loader
    ) =>
        new(
            $"The collection '{loader.Collection}' of {owner.GetType().Name} is the collection of another {other._owner.GetType().Name}: "
                + "a list must not be shared by two owners. Give each owner its own list."
        );

    [Flags]
    private enum QueuedEntryFlags : byte
    {
        None = 0,
        WithRow = 1,
        PostBaseline = 2,
    }

    /// <summary>
    /// Composes queued members with parallel per-entry flags inside the single <c>_queued</c> slot,
    /// exposing a read-only <see cref="IList{T}"/> view so callers cannot desync the flags while
    /// <see cref="PersistentBag{T}"/> keeps its exact size when nothing is queued.
    /// </summary>
    private sealed class QueuedItems : IList<T>
    {
        private const string ImmutableMessage =
            "Queued collection entries cannot be mutated through IList<T>.";

        private readonly List<T> _items;
        private readonly List<QueuedEntryFlags> _flags;

        public QueuedItems()
        {
            _items = [];
            _flags = [];
        }

        public QueuedItems(T[] items, QueuedEntryFlags flags)
        {
            _items = new List<T>(items.Length);
            _flags = new List<QueuedEntryFlags>(items.Length);

            foreach (var item in items)
            {
                _items.Add(item);
                _flags.Add(flags);
            }
        }

        public QueuedItems(IList<T> items)
        {
            _items = new List<T>(items.Count);
            _flags = new List<QueuedEntryFlags>(items.Count);

            for (var index = 0; index < items.Count; index++)
            {
                AddEntry(items[index], withRow: false, postBaseline: true);
            }
        }

        private QueuedItems(int capacity)
        {
            _items = new List<T>(capacity);
            _flags = new List<QueuedEntryFlags>(capacity);
        }

        public int Count => _items.Count;

        public bool IsReadOnly => true;

        public bool HasAnyWithRow => HasFlag(QueuedEntryFlags.WithRow);

        public bool HasAnyPostBaseline => HasFlag(QueuedEntryFlags.PostBaseline);

        public T this[int index]
        {
            get => _items[index];
            set => throw new NotSupportedException(ImmutableMessage);
        }

        public IEnumerator<T> GetEnumerator() => _items.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public bool Contains(T item) => _items.Contains(item);

        public int IndexOf(T item) => _items.IndexOf(item);

        public void CopyTo(T[] array, int arrayIndex) => _items.CopyTo(array, arrayIndex);

        public void Add(T item) => throw new NotSupportedException(ImmutableMessage);

        public void Insert(int index, T item) => throw new NotSupportedException(ImmutableMessage);

        public bool Remove(T item) => throw new NotSupportedException(ImmutableMessage);

        public void RemoveAt(int index) => throw new NotSupportedException(ImmutableMessage);

        public void Clear() => throw new NotSupportedException(ImmutableMessage);

        public void AddEntry(T item, bool withRow, bool postBaseline)
        {
            _items.Add(item);
            _flags.Add(FlagsFor(withRow, postBaseline));
        }

        public bool MarkBaseline(CollectionLoader<T> loader)
        {
            var hasAnyWithRow = false;

            for (var index = 0; index < _items.Count; index++)
            {
                var item = _items[index];
                var withRow = item is not null && IsRowStanding(loader.StandingOf(item));

                _flags[index] = withRow ? QueuedEntryFlags.WithRow : QueuedEntryFlags.None;
                hasAnyWithRow |= withRow;
            }

            return hasAnyWithRow;
        }

        public void KeepOnlyUntracked(CollectionLoader<T> loader)
        {
            var kept = 0;

            for (var index = 0; index < _items.Count; index++)
            {
                var member = _items[index];

                if (member is not null && loader.StandingOf(member) == EntityStanding.Untracked)
                {
                    _items[kept] = member;
                    _flags[kept] = QueuedEntryFlags.None;
                    kept++;
                }
            }

            var removed = _items.Count - kept;

            if (removed > 0)
            {
                _items.RemoveRange(kept, removed);
                _flags.RemoveRange(kept, removed);
            }
        }

        public bool HoldsInstance(T member)
        {
            foreach (var item in _items)
            {
                if (ReferenceEquals(item, member))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Removes every occurrence of a member, telling what the removed ones were.</summary>
        public bool Remove(T member, out bool hadRow, out bool postBaseline)
        {
            var removed = false;

            hadRow = false;
            postBaseline = false;

            for (var index = _items.Count - 1; index >= 0; index--)
            {
                if (!ReferenceEquals(_items[index], member))
                {
                    continue;
                }

                hadRow |= (_flags[index] & QueuedEntryFlags.WithRow) != 0;
                postBaseline |= (_flags[index] & QueuedEntryFlags.PostBaseline) != 0;
                _items.RemoveAt(index);
                _flags.RemoveAt(index);
                removed = true;
            }

            return removed;
        }

        /// <summary>Keeps only the members a predicate holds for, as entries of the baseline.</summary>
        public void KeepOnly<TState>(TState state, Func<TState, T, bool> keeps)
        {
            var kept = 0;

            for (var index = 0; index < _items.Count; index++)
            {
                var member = _items[index];

                if (keeps(state, member))
                {
                    _items[kept] = member;
                    _flags[kept] = QueuedEntryFlags.None;
                    kept++;
                }
            }

            _items.RemoveRange(kept, _items.Count - kept);
            _flags.RemoveRange(kept, _flags.Count - kept);
        }

        public bool RemoveWithRow(T member)
        {
            var removed = false;

            for (var index = _items.Count - 1; index >= 0; index--)
            {
                if (
                    (_flags[index] & QueuedEntryFlags.WithRow) != 0
                    && ReferenceEquals(_items[index], member)
                )
                {
                    _items.RemoveAt(index);
                    _flags.RemoveAt(index);
                    removed = true;
                }
            }

            return removed;
        }

        public QueuedItems CloneForRebound(
            CollectionLoader<T>? loader,
            bool forcePostBaseline,
            out List<T>? promotedWithRow
        )
        {
            var clone = new QueuedItems(_items.Count);

            promotedWithRow = null;

            for (var index = 0; index < _items.Count; index++)
            {
                var item = _items[index];

                var withRow =
                    loader is not null
                    && item is not null
                    && IsRowStanding(loader.StandingOf(item));

                if (withRow)
                {
                    (promotedWithRow ??= []).Add(item!);
                }

                var postBaseline =
                    forcePostBaseline || (_flags[index] & QueuedEntryFlags.PostBaseline) != 0;

                clone.AddEntry(item!, withRow, postBaseline);
            }

            return clone;
        }

        private bool HasFlag(QueuedEntryFlags flag)
        {
            for (var index = 0; index < _flags.Count; index++)
            {
                if ((_flags[index] & flag) != 0)
                {
                    return true;
                }
            }

            return false;
        }

        private static QueuedEntryFlags FlagsFor(bool withRow, bool postBaseline) =>
            (withRow ? QueuedEntryFlags.WithRow : QueuedEntryFlags.None)
            | (postBaseline ? QueuedEntryFlags.PostBaseline : QueuedEntryFlags.None);
    }
}
