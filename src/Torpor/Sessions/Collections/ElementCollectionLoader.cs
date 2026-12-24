using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The loader contract of a persistent element collection (ADR-0036): deliberately separate from
/// <see cref="CollectionLoader{TChild}"/> so value-type and scalar elements avoid entity-tracking
/// constraints and never touch <c>QueuedRowRegistry</c>.
/// </summary>
/// <typeparam name="TElement">The scalar, converted, enum, or component element type.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public abstract class ElementCollectionLoader<TElement>
{
    // Only the owners whose list was replaced, or that were deleted or evicted: a load records none.
    private ConditionalWeakTable<object, ElementOwnerChange>? _changes;
    private int _generation;
    private int _clearedAt;

    internal ElementCollectionLoader(
        Type ownerType,
        string collection,
        bool optimisticLock,
        bool readOnly = false
    )
    {
        OwnerType = ownerType;
        Collection = collection;
        OptimisticLock = optimisticLock;
        IsReadOnly = readOnly;
    }

    internal Type OwnerType { get; }

    /// <summary>
    /// The number of the last replacement or removal. A bag that saw this number is up to date,
    /// which is all a clean flush compares.
    /// </summary>
    internal int Generation => _generation;

    internal string Collection { get; }

    internal bool OptimisticLock { get; }

    internal bool IsReadOnly { get; }

    internal virtual bool AllowDatabaseTypes => false;

    internal abstract bool IsLoadedBy(object session);

    internal abstract void ThrowIfDisconnected(object owner);

    internal abstract LazyInitializationException Evicted(object owner);

    internal abstract List<TElement> Load(object owner);

    internal abstract ValueTask<List<TElement>> LoadAsync(
        object owner,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Records an accepted write of an owner's list. One that replaced the rows of an owner that
    /// was not added starts the record of the owner; every later write of it is then numbered.
    /// </summary>
    internal void Written(object owner, bool replaced)
    {
        if (_changes is not null && _changes.TryGetValue(owner, out var change))
        {
            change.ReplacedAt = ++_generation;
        }
        else if (replaced)
        {
            ChangeOf(owner).ReplacedAt = ++_generation;
        }
    }

    /// <summary>
    /// Starts the record of an owner whose field took an unread list of elsewhere, which writes
    /// nothing now: the lists the owner had before must still see the next write.
    /// </summary>
    internal void Watch(object owner) => ChangeOf(owner);

    /// <summary>Records that the session no longer tracks an owner: it was deleted or evicted.</summary>
    internal void OwnerGone(object owner) => ChangeOf(owner).RemovedAt = ++_generation;

    /// <summary>Records, for every owner at once, that the session was cleared.</summary>
    internal void Cleared()
    {
        _clearedAt = ++_generation;
        _changes = null;
    }

    internal bool RemovedSince(object owner, int seen) =>
        _clearedAt > seen
        || (
            _changes is not null
            && _changes.TryGetValue(owner, out var change)
            && change.RemovedAt > seen
        );

    internal bool ReplacedSince(object owner, int seen) =>
        _changes is not null
        && _changes.TryGetValue(owner, out var change)
        && change.ReplacedAt > seen;

    private ElementOwnerChange ChangeOf(object owner) =>
        (_changes ??= new()).GetValue(owner, static _ => new ElementOwnerChange());

    internal void ThrowIfReadOnly(object owner)
    {
        if (IsReadOnly)
        {
            throw new NotSupportedException(ReadOnlyMessage(owner));
        }
    }

    private protected virtual string ReadOnlyMessage(object owner) =>
        $"Cannot modify the {typeof(TElement).Name} element collection '{Collection}' of {OwnerType.Name}: the collection is read-only.";
}
