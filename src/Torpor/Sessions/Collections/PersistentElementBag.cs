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
        IElementCollectionBag,
        IElementList<TElement>
{
    private readonly object _owner;
    private readonly ElementCollectionLoader<TElement> _loader;

    private IList<TElement>? _items;
    private StoredRowsState _storedRows;
    private bool _modified;
    private bool _detached;

    // The loader's number when the bag was created, written or last brought up to date.
    private int _seen;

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
        _seen = loader.Generation;
    }

    public object Owner => _owner;

    public ElementCollectionLoader<TElement> Loader => _loader;

    object IElementCollectionBag.Loader => _loader;

    public bool IsInitialized => _items is not null;

    public bool IsDetached
    {
        get
        {
            Sync();

            return _detached;
        }
    }

    public bool Modified
    {
        get
        {
            Sync();

            return _modified;
        }
    }

    /// <summary>
    /// <see cref="Modified"/> of a bag <see cref="Adopt"/> or <see cref="AdoptAdded"/> just
    /// returned, which they brought up to date: the write pass compares the loader's number once.
    /// </summary>
    internal bool AdoptedModified => _modified;

    public StoredRowsState StoredRows
    {
        get
        {
            Sync();

            return _storedRows;
        }
    }

    public int LoadedCount => _items?.Count ?? 0;

    public bool Touched { get; set; }

    public int Count => Loaded().Count;

    public bool IsReadOnly => _loader.IsReadOnly;

    public TElement this[int index]
    {
        get => Loaded()[index];
        set
        {
            _loader.ThrowIfReadOnly(_owner);
            ThrowIfNull(value);
            Loaded()[index] = value;
            _modified = true;
        }
    }

    /// <summary>Reads an already-loaded element without invoking lazy initialization.</summary>
    TElement IElementList<TElement>.ItemAt(int index) => _items![index];

    public IEnumerator<TElement> GetEnumerator() => Loaded().GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    public bool Contains(TElement item) => Loaded().Contains(item);

    public int IndexOf(TElement item) => Loaded().IndexOf(item);

    public void CopyTo(TElement[] array, int arrayIndex) => Loaded().CopyTo(array, arrayIndex);

    public void Add(TElement item)
    {
        _loader.ThrowIfReadOnly(_owner);
        ThrowIfNull(item);
        Loaded().Add(item);
        _modified = true;
    }

    public void Insert(int index, TElement item)
    {
        _loader.ThrowIfReadOnly(_owner);
        ThrowIfNull(item);
        Loaded().Insert(index, item);
        _modified = true;
    }

    public bool Remove(TElement item)
    {
        _loader.ThrowIfReadOnly(_owner);

        if (!Loaded().Remove(item))
        {
            return false;
        }

        _modified = true;

        return true;
    }

    public void RemoveAt(int index)
    {
        _loader.ThrowIfReadOnly(_owner);
        Loaded().RemoveAt(index);
        _modified = true;
    }

    public void Clear()
    {
        _loader.ThrowIfReadOnly(_owner);

        var items = Loaded();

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
        !IsDetached && _loader.IsLoadedBy(session);

    void IPersistentCollection.Accepted() => Accept(ownerIsAdded: false);

    public void Accept(bool ownerIsAdded)
    {
        // Rows it did not know were replaced, unless the owner is new and had none.
        var replaced = !ownerIsAdded && _storedRows == StoredRowsState.Unknown;

        _modified = false;

        if (_items is { } items)
        {
            _storedRows = items.Count > 0 ? StoredRowsState.NonEmpty : StoredRowsState.Empty;
        }

        _loader.Written(_owner, replaced);
        _seen = _loader.Generation;
    }

    /// <summary>
    /// On promotion from read-only (ADR-0032, Decision 5), unloads a modified bag so pre-promotion
    /// edits never leak into a later whole-collection replacement; an unmodified bag stays intact.
    /// </summary>
    public void Rebaseline()
    {
        if (!Modified || _detached)
        {
            return;
        }

        _modified = false;
        _items = null;
        _storedRows = StoredRowsState.Unknown;
    }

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

            if (ReferenceEquals(existing._loader, loader) && !existing.IsDetached)
            {
                return existing;
            }

            var rebound = new PersistentElementBag<TElement>(
                owner,
                loader,
                existing._items is null ? null : new List<TElement>(existing._items),
                StoredRowsState.Unknown,
                modified: existing._items is not null || existing.Modified
            );

            if (!rebound._modified)
            {
                loader.Watch(owner);
            }

            field = rebound;

            return rebound;
        }

        var wrapped = new PersistentElementBag<TElement>(
            owner,
            loader,
            CopyAndValidate(field, loader),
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

            // A new owner has no rows, so a list that would write none is not the one it holds.
            if (
                ReferenceEquals(existing._loader, loader)
                && !existing.IsDetached
                && existing._modified
            )
            {
                return existing;
            }

            var rebound = new PersistentElementBag<TElement>(
                owner,
                loader,
                existing._items is null
                    ? new List<TElement>()
                    : new List<TElement>(existing._items),
                StoredRowsState.Unknown,
                modified: true
            );

            field = rebound;

            return rebound;
        }

        var wrapped = new PersistentElementBag<TElement>(
            owner,
            loader,
            CopyAndValidate(field, loader),
            StoredRowsState.Unknown,
            modified: true
        );

        field = wrapped;

        return wrapped;
    }

    internal static void EnsureAdoptable(
        IList<TElement>? field,
        object owner,
        ElementCollectionLoader<TElement> loader
    )
    {
        if (field is null)
        {
            return;
        }

        if (field is PersistentElementBag<TElement> bag)
        {
            EnsureNotShared(bag, owner, loader);

            return;
        }

        if (default(TElement) is null)
        {
            for (var index = 0; index < field.Count; index++)
            {
                if (field[index] is null)
                {
                    throw NullElement(loader, nameof(field));
                }
            }
        }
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
        // Rows read now are the stored ones: what happened before is not about them.
        Sync();
        _items = rows;
        _storedRows = rows.Count > 0 ? StoredRowsState.NonEmpty : StoredRowsState.Empty;
    }

    private void Sync()
    {
        if (_seen != _loader.Generation)
        {
            CatchUp();
        }
    }

    // A bag of a removed owner is detached. One whose rows another list was written over knows
    // none of them: given back to the owner, it replaces them. An unloaded one reads them when used.
    private void CatchUp()
    {
        var seen = _seen;

        _seen = _loader.Generation;

        if (_loader.RemovedSince(_owner, seen))
        {
            _detached = true;
        }
        else if (_items is not null && _loader.ReplacedSince(_owner, seen))
        {
            _storedRows = StoredRowsState.Unknown;
            _modified = true;
        }
    }

    private void ThrowIfDetached()
    {
        if (IsDetached)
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

    private static ArgumentNullException NullElement(
        ElementCollectionLoader<TElement> loader,
        string paramName
    ) =>
        new(
            paramName,
            $"The element collection '{loader.Collection}' of {loader.OwnerType.Name} cannot contain null elements."
        );

    private static List<TElement> CopyAndValidate(
        IList<TElement>? field,
        ElementCollectionLoader<TElement> loader
    )
    {
        if (field is null || field.Count == 0)
        {
            return [];
        }

        var copy = new List<TElement>(field.Count);

        for (var index = 0; index < field.Count; index++)
        {
            var item = field[index];

            if (default(TElement) is null && item is null)
            {
                throw NullElement(loader, nameof(field));
            }

            copy.Add(item);
        }

        return copy;
    }
}
