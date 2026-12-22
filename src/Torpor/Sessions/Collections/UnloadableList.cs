using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Collections;

/// <summary>
/// What a session puts in a many-to-many field until it can load one (ADR-0035): every read and
/// write of its members throws, so an unloaded collection is never mistaken for an empty one and a
/// change is never dropped. It is never loaded, never settles and belongs to no session, but it
/// remembers its entity, so a list moved to another one is a replaced list.
/// </summary>
internal sealed class UnloadableList<T>(object entity, string collection, bool fromLoad)
    : IList<T>,
        IReadOnlyList<T>,
        IPersistentCollection
{
    /// <summary>Whether this is the list a session put in that entity's field.</summary>
    public bool BelongsTo(object other) => ReferenceEquals(entity, other);

    /// <summary>Whether it stands for the members of a row, which nothing has read.</summary>
    public bool HidesStoredMembers => fromLoad;

    public int Count => throw Refusal();

    public bool IsReadOnly => throw Refusal();

    bool IPersistentCollection.IsInitialized => false;

    bool IPersistentCollection.IsDetached => false;

    bool IPersistentCollection.Modified => false;

    bool IPersistentCollection.Touched { get; set; }

    public T this[int index]
    {
        get => throw Refusal();
        set => throw Refusal();
    }

    bool IPersistentCollection.IsLoadedBy(object session) => true;

    void IPersistentCollection.Initialize() => throw Refusal();

    ValueTask IPersistentCollection.InitializeAsync(CancellationToken cancellationToken) =>
        ValueTask.FromException(Refusal());

    void IPersistentCollection.Accepted() { }

    public void Add(T item) => throw Refusal();

    public void Clear() => throw Refusal();

    public bool Contains(T item) => throw Refusal();

    public void CopyTo(T[] array, int arrayIndex) => throw Refusal();

    public IEnumerator<T> GetEnumerator() => throw Refusal();

    public int IndexOf(T item) => throw Refusal();

    public void Insert(int index, T item) => throw Refusal();

    public bool Remove(T item) => throw Refusal();

    public void RemoveAt(int index) => throw Refusal();

    IEnumerator IEnumerable.GetEnumerator() => throw Refusal();

    private NotSupportedException Refusal() =>
        ManyToManyNotSupported.Of(entity.GetType(), collection);
}
