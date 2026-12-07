using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The loader of one collection edge in one session (ADR-0009, Decision 3): it selects the children
/// by foreign key through the session's tracked entity path, so every row joins the identity map
/// and a child that is already tracked is returned as it is.
/// </summary>
/// <typeparam name="TChild">The member entity.</typeparam>
internal sealed class SessionCollectionLoader<TChild> : CollectionLoader<TChild>
    where TChild : class
{
    private readonly ICollectionSource _source;
    private readonly ICollectionOwnerKey _ownerKey;
    private readonly string _select;

    public SessionCollectionLoader(
        ICollectionSource source,
        Type ownerType,
        OneToManyEdge edge,
        string select,
        ICollectionOwnerKey ownerKey
    )
        : base(ownerType, edge.Collection, edge.Cascade)
    {
        _source = source;
        _select = select;
        _ownerKey = ownerKey;
    }

    internal override bool IsLoadedBy(object session) => ReferenceEquals(_source, session);

    internal override void ThrowIfDisconnected(object owner)
    {
        if (_source.IsDisposed)
        {
            throw Disposed(owner);
        }
    }

    internal override IList<TChild> Load(object owner)
    {
        ThrowIfDisconnected(owner);

        return _source.ReadChildren<TChild>(_select, _ownerKey, owner);
    }

    internal override void EnsurePending(IList<TChild>? members)
    {
        if (members is null)
        {
            return;
        }

        foreach (var member in members)
        {
            _source.EnsureChild(member);
        }
    }

    internal override ValueTask<IList<TChild>> LoadAsync(
        object owner,
        CancellationToken cancellationToken
    )
    {
        if (_source.IsDisposed)
        {
            return ValueTask.FromException<IList<TChild>>(Disposed(owner));
        }

        return _source.ReadChildrenAsync<TChild>(_select, _ownerKey, owner, cancellationToken);
    }

    private LazyInitializationException Disposed(object owner) =>
        new(typeof(TChild), Collection, _ownerKey.Identify(owner), OwnerType);
}
