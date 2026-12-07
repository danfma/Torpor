using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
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
    private readonly ILoaderSession _session;
    private readonly ICollectionOwnerKey _ownerKey;
    private readonly string _select;

    public SessionCollectionLoader(
        ILoaderSession session,
        Type ownerType,
        OneToManyEdge edge,
        string select,
        ICollectionOwnerKey ownerKey
    )
        : base(ownerType, edge.Collection, edge.Cascade)
    {
        _session = session;
        _select = select;
        _ownerKey = ownerKey;
    }

    internal override void ThrowIfDisconnected(object owner)
    {
        if (_session.IsDisposed)
        {
            throw Disposed(owner);
        }
    }

    internal override IList<TChild> Load(object owner)
    {
        ThrowIfDisconnected(owner);

        return _session.ReadChildren<TChild>(_select, _ownerKey, owner);
    }

    internal override ValueTask<IList<TChild>> LoadAsync(
        object owner,
        CancellationToken cancellationToken
    )
    {
        if (_session.IsDisposed)
        {
            return ValueTask.FromException<IList<TChild>>(Disposed(owner));
        }

        return _session.ReadChildrenAsync<TChild>(_select, _ownerKey, owner, cancellationToken);
    }

    private LazyInitializationException Disposed(object owner) =>
        new(typeof(TChild), Collection, _ownerKey.Identify(owner), OwnerType);
}
