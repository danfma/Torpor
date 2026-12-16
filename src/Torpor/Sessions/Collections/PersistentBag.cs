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
internal sealed class PersistentBag<T> : IList<T>, IPersistentCollection
    where T : class
{
    private readonly object _owner;
    private readonly CollectionLoader<T> _loader;

    private IList<T>? _items;
    private List<T>? _queued;
    private T[]? _snapshot;
    private bool _modified;
    private bool _holdsDomainMembers;
    private bool _detached;

    // Whether the snapshot holds members added while the owner was read-only that the session does
    // not track (ADR-0032, Decision 5): they are part of the membership a promotion took as the
    // baseline, so none is admitted, and removing one changes no row. A bool, not a list of its own,
    // so the bag keeps its size; for a bag that keeps no snapshot of its own the snapshot holds
    // only them.
    private bool _holdsUnwritten;

    internal PersistentBag(object owner, CollectionLoader<T> loader, IList<T>? items, bool modified)
    {
        _owner = owner;
        _loader = loader;
        _items = items;
        _modified = modified;
    }

    /// <summary>Gets the entity that owns the bag.</summary>
    internal object Owner => _owner;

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

    /// <inheritdoc />
    public int Count => Loaded().Count;

    /// <inheritdoc />
    public bool IsReadOnly => false;

    /// <inheritdoc />
    public T this[int index]
    {
        get => Loaded()[index];
        set
        {
            var items = Loaded();
            var replaced = items[index];

            items[index] = value;
            ForgetUnwritten(items, replaced);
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
    /// <exception cref="LazyInitializationException">The bag is uninitialized and its session is disposed.</exception>
    public void Add(T item)
    {
        _modified = true;

        if (_items is { } items)
        {
            items.Add(item);

            return;
        }

        ThrowIfCannotLoad();
        (_queued ??= []).Add(item);
    }

    /// <inheritdoc />
    public void Insert(int index, T item)
    {
        Loaded().Insert(index, item);
        _modified = true;
    }

    /// <inheritdoc />
    public bool Remove(T item)
    {
        var removed = Loaded().Remove(item);

        if (removed)
        {
            Removed(_items!, item);
        }

        return removed;
    }

    /// <inheritdoc />
    public void RemoveAt(int index)
    {
        var items = Loaded();
        var item = items[index];

        items.RemoveAt(index);
        Removed(items, item);
    }

    /// <inheritdoc />
    public void Clear()
    {
        var items = Loaded();

        if (!_holdsUnwritten)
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

    /// <summary>Gets the members the bag held when it was loaded or last flushed, to find orphans.</summary>
    /// <returns>The snapshot; empty when the bag keeps none.</returns>
    internal ReadOnlySpan<T> Snapshot() => _snapshot;

    bool IPersistentCollection.IsLoadedBy(object session) =>
        !_detached && _loader.IsLoadedBy(session);

    /// <summary>
    /// Detaches the bag from its session, whose owner it evicted or which cleared (ADR-0031,
    /// Decision 2, item 3): an initialized bag keeps its members as an ordinary list; an
    /// uninitialized one throws <see cref="LazyInitializationException"/> when read or added to.
    /// </summary>
    internal void Detach() => _detached = true;

    void IPersistentCollection.Accepted()
    {
        // Rebaseline gives an unloaded bag a snapshot only to hold its unwritten members, which the
        // rebuilt queue below relies on.
        Debug.Assert(
            _items is not null || _snapshot is null || _holdsUnwritten,
            "An unloaded bag keeps a snapshot only for its unwritten members."
        );

        _modified = false;

        // The queue is spent when a Persist cascade inserted its members; without one nothing
        // persisted them, so they must still be there when the collection loads. Neither did the
        // cascade persist the unwritten ones, which an unloaded bag's snapshot holds alone.
        if ((_loader.Cascade & Cascade.Persist) != 0)
        {
            _queued =
                _holdsUnwritten && _items is null && _snapshot is { Length: > 0 } unwritten
                    ? new List<T>(unwritten)
                    : null;
        }

        if (_loader.KeepsSnapshot && _items is { } items)
        {
            _snapshot = Copy(items);
        }
    }

    /// <summary>
    /// Takes the current membership as the one the bag was read with, for an owner promoted from
    /// read-only (ADR-0032, Decision 5): the bag is unmodified, and the members it holds are its
    /// snapshot, so a member removed while the owner was read-only is no orphan. A member added
    /// while the owner was read-only that the session does not track is <b>unwritten</b>: it stays
    /// in the bag (queued while the bag is unloaded, so the collection still holds it when it
    /// loads), but no later change admits it, and removing it changes nothing to write, so a later
    /// change writes only itself.
    /// </summary>
    internal void Rebaseline()
    {
        if (!_modified)
        {
            return;
        }

        _modified = false;

        if (_loader.KeepsSnapshot && _items is { } items)
        {
            _snapshot = Copy(items);
            _holdsUnwritten = HasUntracked(items);

            return;
        }

        // An unloaded bag has no snapshot before it loads, and one that keeps none has none at all:
        // either holds the unwritten members alone.
        _snapshot = Untracked(Members);
        _holdsUnwritten = _snapshot is not null;
    }

    /// <summary>
    /// Tells whether a member is one a promotion took as part of the baseline although the session
    /// never wrote it (see <see cref="Rebaseline"/>): no cascade admits it.
    /// </summary>
    /// <param name="member">A member the bag holds.</param>
    /// <returns><see langword="true"/> if the member is unwritten.</returns>
    internal bool IsUnwritten(T member) =>
        _holdsUnwritten && HoldsInstance(_snapshot, member) && !_loader.Tracks(member);

    /// <summary>
    /// Records the removal of a member: a change of the membership, unless the member was
    /// unwritten, which no row holds; it leaves the baseline once the bag no longer holds it, so
    /// adding it again is a change.
    /// </summary>
    private void Removed(IList<T> items, T item)
    {
        if (!ForgetUnwritten(items, item))
        {
            _modified = true;
        }
    }

    /// <summary>
    /// Takes an unwritten member out of the snapshot when <paramref name="items"/> no longer holds
    /// it. While another occurrence of the instance stays, it stays unwritten: its position changed,
    /// not its state.
    /// </summary>
    /// <returns><see langword="true"/> if the member was unwritten.</returns>
    private bool ForgetUnwritten(IList<T> items, T item)
    {
        if (!IsUnwritten(item))
        {
            return false;
        }

        if (!ContainsInstance(items, item))
        {
            _snapshot = Without(_snapshot!, item);
        }

        return true;
    }

    private bool HasUntracked(IList<T> members)
    {
        foreach (var member in members)
        {
            if (!_loader.Tracks(member))
            {
                return true;
            }
        }

        return false;
    }

    private T[]? Untracked(IList<T>? members)
    {
        if (members is null)
        {
            return null;
        }

        List<T>? untracked = null;

        foreach (var member in members)
        {
            if (!_loader.Tracks(member))
            {
                (untracked ??= []).Add(member);
            }
        }

        return untracked?.ToArray();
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
        _loader.LinkLoaded(rows, _owner);

        if (_loader.KeepsSnapshot)
        {
            // The unwritten members queued before the load stay in the baseline beside the rows.
            _snapshot = _holdsUnwritten ? [.. rows, .. _snapshot!] : Copy(rows);
        }

        if (_queued is { } queued)
        {
            foreach (var added in queued)
            {
                if (!ContainsInstance(rows, added))
                {
                    rows.Add(added);
                }
            }
        }

        _items = rows;
    }

    /// <summary>Gives the same members to a bag of another session, which keeps its state: uninitialized stays so.</summary>
    private PersistentBag<T> Rebound(CollectionLoader<T> loader) =>
        new(_owner, loader, _items is null ? null : new List<T>(_items), _modified)
        {
            _snapshot = _snapshot,
            _holdsUnwritten = _holdsUnwritten,
            _holdsDomainMembers = _holdsDomainMembers,
            _queued = _queued is null ? null : new List<T>(_queued),
        };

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
    )
    {
        if (Reuse(ref field, owner, loader) is { } reused)
        {
            return reused;
        }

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

        var bag = Adopt(ref field, owner, loader);

        if (foreign)
        {
            bag._modified = true;
            bag._snapshot = null;
            bag._holdsUnwritten = false;
        }

        if (bag is { _items: null, _holdsDomainMembers: true })
        {
            bag._items = new List<T>(bag._queued ?? []);
            bag._queued = null;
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

        if (Reuse(ref field, owner, loader) is { } reused)
        {
            return reused;
        }

        var unseen = new PersistentBag<T>(owner, loader, items: null, modified: true)
        {
            _queued = field is { Count: > 0 } ? new List<T>(field) : null,
            _holdsDomainMembers = true,
        };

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
        CollectionLoader<T> loader
    )
    {
        switch (field)
        {
            case PersistentBag<T> other when CollectionField.IsShared(other, owner):
                throw SharedCollection(other, owner, loader);
            case PersistentBag<T> own when ReferenceEquals(own._loader, loader) && !own._detached:
                return own;
            case PersistentBag<T> foreign:
                var rebound = foreign.Rebound(loader);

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

    /// <summary>A copy of <paramref name="items"/> without any occurrence of <paramref name="removed"/>, which it holds.</summary>
    private static T[] Without(T[] items, T removed)
    {
        var kept = new List<T>(items.Length);

        foreach (var item in items)
        {
            if (!ReferenceEquals(item, removed))
            {
                kept.Add(item);
            }
        }

        return kept.ToArray();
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

    internal static InvalidOperationException SharedCollection(
        PersistentBag<T> other,
        object owner,
        CollectionLoader<T> loader
    ) =>
        new(
            $"The collection '{loader.Collection}' of {owner.GetType().Name} is the collection of another {other._owner.GetType().Name}: "
                + "a list must not be shared by two owners. Give each owner its own list."
        );
}
