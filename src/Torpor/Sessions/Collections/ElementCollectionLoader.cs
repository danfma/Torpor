using System;
using System.Collections.Generic;
using System.ComponentModel;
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

    private ElementBagSnapshots<TElement>? _snapshots;

    internal Type OwnerType { get; }

    /// <summary>The bags that know the rows of each owner; a stateless loader writes none and keeps none.</summary>
    internal ElementBagSnapshots<TElement> Snapshots => _snapshots ??= new();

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
