using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>The fetch of a collection of <typeparamref name="TChild"/> members; see <see cref="CollectionFetch"/>.</summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal sealed class CollectionFetch<TChild> : CollectionFetch
    where TChild : class
{
    private readonly ICollectionSource _source;
    private readonly CollectionLoader<TChild> _loader;
    private readonly CollectionFieldReader _field;
    private readonly FetchSelects _selects;
    private readonly List<object> _owners = [];

    private List<TChild>[] _children = [];

    /// <param name="source">The session that reads the children.</param>
    /// <param name="loader">The session's loader of the edge, which every fetched bag belongs to.</param>
    /// <param name="field">The reader of the edge's collection field.</param>
    /// <param name="selects">The edge's selects and the owner's key.</param>
    public CollectionFetch(
        ICollectionSource source,
        CollectionLoader<TChild> loader,
        CollectionFieldReader field,
        FetchSelects selects
    )
    {
        _source = source;
        _loader = loader;
        _field = field;
        _selects = selects;
    }

    public override void Execute(IReadOnlyList<object> parents, CallStaging? staging)
    {
        if (SelectOwners(parents))
        {
            _children = _source.FetchChildren<TChild>(Request(), staging);
        }
    }

    public override async ValueTask ExecuteAsync(
        IReadOnlyList<object> parents,
        CallStaging? staging,
        CancellationToken cancellationToken
    )
    {
        if (SelectOwners(parents))
        {
            _children = await _source
                .FetchChildrenAsync<TChild>(Request(), staging, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public override void Fill()
    {
        for (var i = 0; i < _owners.Count; i++)
        {
            BagOf(_owners[i]).FillLoaded(_children[i]);
        }
    }

    /// <summary>
    /// Keeps the distinct parents whose field holds an uninitialized bag of this session's loader
    /// that they own; an initialized bag is never refreshed and an added owner's wrapped bag never
    /// loaded. The members queued on a kept bag are verified with the throwing check.
    /// </summary>
    /// <returns>Whether any parent was kept.</returns>
    private bool SelectOwners(IReadOnlyList<object> parents)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach (var parent in parents)
        {
            if (
                !seen.Add(parent)
                || _field.Read(parent) is not PersistentBag<TChild> { IsInitialized: false } bag
                || !ReferenceEquals(bag.Loader, _loader)
                || !ReferenceEquals(bag.Owner, parent)
            )
            {
                continue;
            }

            bag.EnsureQueuedPending();
            _owners.Add(parent);
        }

        return _owners.Count > 0;
    }

    /// <summary>One owner reads with the scalar select, more with the array select; the first owner leads.</summary>
    private CollectionBatchRequest Request() =>
        new(
            _owners.Count == 1 ? _selects.Single : _selects.Array,
            _selects.ForeignKeyColumn,
            _selects.OwnerKey,
            _owners[0],
            _owners.GetRange(1, _owners.Count - 1)
        );

    private PersistentBag<TChild> BagOf(object owner) => (PersistentBag<TChild>)_field.Read(owner)!;
}

/// <summary>The statements of a collection edge a fetch uses, and the owner's key that binds them.</summary>
/// <param name="Single">The select by one owner's key.</param>
/// <param name="Array">The select by an array of owner keys.</param>
/// <param name="ForeignKeyColumn">The child's column that holds the owner's key.</param>
/// <param name="OwnerKey">The owner's key, as its persistence binds it.</param>
internal readonly record struct FetchSelects(
    string Single,
    string Array,
    string ForeignKeyColumn,
    ICollectionOwnerKey OwnerKey
);
