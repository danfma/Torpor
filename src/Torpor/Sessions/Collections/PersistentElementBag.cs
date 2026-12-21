using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Collections;

/// <summary>
/// Unordered persistent bag of scalar, converted, enum, or component elements (ADR-0036, Decision 2).
/// Elements are never tracked entities and never register in <c>QueuedRowRegistry</c>.
/// </summary>
/// <typeparam name="TElement">The non-nullable element type.</typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
internal sealed class PersistentElementBag<TElement>
    : IList<TElement>,
        IPersistentCollection,
        IElementCollectionBag
{
    private readonly object _owner;
    private readonly ElementCollectionLoader<TElement> _loader;

    private IList<TElement>? _items;
    private StoredRowsState _storedRows;
    private bool _modified;
    private bool _detached;

    private PersistentElementBag(
        object owner,
        ElementCollectionLoader<TElement> loader,
        IList<TElement>? items,
        StoredRowsState storedRows,
        bool modified
    )
    {
        _owner = owner;
        _loader = loader;
        _items = items;
        _storedRows = storedRows;
        _modified = modified;
    }

    public object Owner => _owner;

    public ElementCollectionLoader<TElement> Loader => _loader;

    object IElementCollectionBag.Loader => _loader;

    public bool IsInitialized => _items is not null;

    public bool IsDetached => _detached;

    public bool Modified => _modified;

    public StoredRowsState StoredRows => _storedRows;

    public int LoadedCount => _items?.Count ?? 0;

    public bool Touched { get; set; }

    public int Count => Loaded().Count;

    public bool IsReadOnly => _loader.IsReadOnly;

    public TElement this[int index]
    {
        get => Loaded()[index];
        set
        {
            ThrowIfNull(value);

            var items = Loaded();

            _loader.ThrowIfReadOnly(_owner);
            items[index] = value;
            _modified = true;
        }
    }

    /// <summary>Reads an already-loaded element without invoking lazy initialization.</summary>
    internal TElement ItemAt(int index) => _items![index];

    public IEnumerator<TElement> GetEnumerator() => Loaded().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Contains(TElement item) => Loaded().Contains(item);

    public int IndexOf(TElement item) => Loaded().IndexOf(item);

    public void CopyTo(TElement[] array, int arrayIndex) => Loaded().CopyTo(array, arrayIndex);

    public void Add(TElement item)
    {
        ThrowIfNull(item);

        var items = Loaded();

        _loader.ThrowIfReadOnly(_owner);
        items.Add(item);
        _modified = true;
    }

    public void Insert(int index, TElement item)
    {
        ThrowIfNull(item);

        var items = Loaded();

        _loader.ThrowIfReadOnly(_owner);
        items.Insert(index, item);
        _modified = true;
    }

    public bool Remove(TElement item)
    {
        var items = Loaded();

        _loader.ThrowIfReadOnly(_owner);

        if (!items.Remove(item))
        {
            return false;
        }

        _modified = true;

        return true;
    }

    public void RemoveAt(int index)
    {
        var items = Loaded();

        _loader.ThrowIfReadOnly(_owner);
        items.RemoveAt(index);
        _modified = true;
    }

    public void Clear()
    {
        var items = Loaded();

        _loader.ThrowIfReadOnly(_owner);

        if (items.Count == 0)
        {
            return;
        }

        items.Clear();
        _modified = true;
    }

    void IPersistentCollection.Initialize() => Initialize();

    async ValueTask IPersistentCollection.InitializeAsync(CancellationToken cancellationToken)
    {
        if (_items is null)
        {
            ThrowIfDetached();
            Fill(await _loader.LoadAsync(_owner, cancellationToken).ConfigureAwait(false));
        }
    }

    bool IPersistentCollection.IsLoadedBy(object session) =>
        !_detached && _loader.IsLoadedBy(session);

    void IPersistentCollection.Accepted() => Accept(ownerRemoved: false);

    public void Accept(bool ownerRemoved)
    {
        _modified = false;

        if (!ownerRemoved && _items is { } items)
        {
            _storedRows = items.Count > 0 ? StoredRowsState.NonEmpty : StoredRowsState.Empty;
        }
    }

    /// <summary>
    /// On promotion from read-only (ADR-0032, Decision 5), unloads a modified bag so pre-promotion
    /// edits never leak into a later whole-collection replacement; an unmodified bag stays intact.
    /// </summary>
    public void Rebaseline()
    {
        if (!_modified || _detached)
        {
            return;
        }

        _modified = false;
        _items = null;
        _storedRows = StoredRowsState.Unknown;
    }

    public void Detach() => _detached = true;

    internal void FillLoaded(List<TElement> rows)
    {
        if (_items is null)
        {
            Fill(rows);
        }
    }

    internal static PersistentElementBag<TElement> Hydrated(
        object owner,
        ElementCollectionLoader<TElement> loader
    ) => new(owner, loader, items: null, storedRows: StoredRowsState.Unknown, modified: false);

    internal static PersistentElementBag<TElement> Adopt(
        ref IList<TElement> field,
        object owner,
        ElementCollectionLoader<TElement> loader
    )
    {
        if (field is PersistentElementBag<TElement> existing)
        {
            EnsureNotShared(existing, owner, loader);

            if (ReferenceEquals(existing._loader, loader) && !existing._detached)
            {
                return existing;
            }

            var rebound = new PersistentElementBag<TElement>(
                owner,
                loader,
                existing._items is null ? null : new List<TElement>(existing._items),
                StoredRowsState.Unknown,
                modified: existing._items is not null || existing._modified
            );

            field = rebound;

            return rebound;
        }

        var wrapped = new PersistentElementBag<TElement>(
            owner,
            loader,
            CopyIfFixedOrReadOnly(field),
            StoredRowsState.Unknown,
            modified: true
        );

        field = wrapped;

        return wrapped;
    }

    internal static PersistentElementBag<TElement> AdoptAdded(
        ref IList<TElement> field,
        object owner,
        ElementCollectionLoader<TElement> loader
    )
    {
        if (field is PersistentElementBag<TElement> existing)
        {
            EnsureNotShared(existing, owner, loader);

            if (ReferenceEquals(existing._loader, loader) && !existing._detached)
            {
                return existing;
            }

            var rebound = new PersistentElementBag<TElement>(
                owner,
                loader,
                existing._items is null
                    ? new List<TElement>()
                    : new List<TElement>(existing._items),
                StoredRowsState.Empty,
                modified: true
            );

            field = rebound;

            return rebound;
        }

        var wrapped = new PersistentElementBag<TElement>(
            owner,
            loader,
            CopyIfFixedOrReadOnly(field),
            StoredRowsState.Empty,
            modified: true
        );

        field = wrapped;

        return wrapped;
    }

    internal static void EnsureNotShared(
        IList<TElement> field,
        object owner,
        ElementCollectionLoader<TElement> loader
    )
    {
        if (field is PersistentElementBag<TElement> bag && !ReferenceEquals(bag._owner, owner))
        {
            throw new InvalidOperationException(
                $"The element collection '{loader.Collection}' of {loader.OwnerType.Name} is shared by two owners: "
                    + "give each owner its own list instead of reusing a collection instance."
            );
        }
    }

    internal static bool IsShared(PersistentElementBag<TElement> bag, object owner) =>
        !ReferenceEquals(bag._owner, owner);

    private IList<TElement> Loaded()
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
            Fill(_loader.Load(_owner));
        }
    }

    private void Fill(List<TElement> rows)
    {
        _items = rows;
        _storedRows = rows.Count > 0 ? StoredRowsState.NonEmpty : StoredRowsState.Empty;
    }

    private void ThrowIfDetached()
    {
        if (_detached)
        {
            throw _loader.Evicted(_owner);
        }
    }

    private static void ThrowIfNull(TElement item)
    {
        if (item is null)
        {
            throw new ArgumentNullException(nameof(item));
        }
    }

    private static IList<TElement> CopyIfFixedOrReadOnly(IList<TElement>? field)
    {
        if (field is null)
        {
            return new List<TElement>();
        }

        if (field is TElement[] || field.IsReadOnly || field is IList { IsFixedSize: true })
        {
            return new List<TElement>(field);
        }

        return field;
    }
}
