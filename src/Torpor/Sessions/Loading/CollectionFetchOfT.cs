using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>The fetch of a collection of <typeparamref name="TChild"/> members; see <see cref="FetchedAssociation"/>.</summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal sealed class CollectionFetch<TChild> : FetchedAssociation
    where TChild : class
{
    private readonly ICollectionFetchSource _source;
    private readonly CollectionLoader<TChild> _loader;
    private readonly CollectionFieldReader _field;
    private readonly FetchSelects _selects;
    private readonly ReadMode _mode;
    private readonly List<object> _owners = [];

    private List<TChild>[] _children = [];

    /// <param name="source">The session that reads the children.</param>
    /// <param name="loader">The session's loader of the edge, which every fetched bag belongs to.</param>
    /// <param name="field">The reader of the edge's collection field.</param>
    /// <param name="selects">The edge's selects and the owner's key.</param>
    /// <param name="mode">How the call tracks the children (ADR-0032, Decision 3).</param>
    public CollectionFetch(
        ICollectionFetchSource source,
        CollectionLoader<TChild> loader,
        CollectionFieldReader field,
        FetchSelects selects,
        ReadMode mode
    )
    {
        _source = source;
        _loader = loader;
        _field = field;
        _selects = selects;
        _mode = mode;
    }

    public override void Execute(IReadOnlyList<object> parents, CallStaging? staging)
    {
        if (SelectOwners(parents))
        {
            _children = _source.FetchChildren<TChild>(Request(), staging, _mode);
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
                .FetchChildrenAsync<TChild>(Request(), staging, _mode, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    public override void Fill()
    {
        // Every bag is checked before the first takes its rows. Only an owning many-to-many has a
        // check, so no other association walks its owners twice.
        if (_loader.CreatedJoin is not null)
        {
            for (var i = 0; i < _owners.Count; i++)
            {
                BagOf(_owners[i]).EnsureFillable(_children[i]);
            }
        }

        for (var i = 0; i < _owners.Count; i++)
        {
            BagOf(_owners[i]).FillLoaded(_children[i]);
        }

        // Each bag owns its list now; this fetch keeps none.
        _children = [];
    }

    /// <summary>
    /// Keeps the distinct parents whose field holds an uninitialized bag of this session's loader
    /// that they own; an initialized bag is never refreshed and an added owner's wrapped bag never
    /// loaded. The members queued on a kept bag are verified with the throwing check.
    /// </summary>
    /// <returns>Whether any parent was kept.</returns>
    private bool SelectOwners(IReadOnlyList<object> parents)
    {
        // One fetch serves one call; a second execution starts over rather than adding owners twice.
        _owners.Clear();

        if (parents.Count == 0)
        {
            return false;
        }

        if (parents.Count == 1)
        {
            TryAddOwner(parents[0]);

            return _owners.Count > 0;
        }

        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);

        foreach (var parent in parents)
        {
            if (seen.Add(parent))
            {
                TryAddOwner(parent);
            }
        }

        return _owners.Count > 0;
    }

    private void TryAddOwner(object parent)
    {
        if (
            _field.Read(parent) is not PersistentBag<TChild> { IsInitialized: false } bag
            || !ReferenceEquals(bag.Loader, _loader)
            || !ReferenceEquals(bag.Owner, parent)
        )
        {
            return;
        }

        bag.EnsureQueuedPending();
        _owners.Add(parent);
    }

    /// <summary>One owner reads with the scalar select, more with the array select; the first owner leads.</summary>
    private CollectionBatchRequest Request() =>
        new(
            _selects.Array,
            _selects.ForeignKey,
            _selects.OwnerKey,
            _owners[0],
            _owners.GetRange(1, _owners.Count - 1),
            _selects.Single,
            _loader.AllowDatabaseTypes,
            _loader.Scope
        );

    private PersistentBag<TChild> BagOf(object owner) => (PersistentBag<TChild>)_field.Read(owner)!;
}
