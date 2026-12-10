using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Collections;

namespace Torpor.Tests.Sessions.Fakes;

internal sealed class InspectionLoader(Cascade cascade, ICollectionOwnerKey? key = null)
    : CollectionLoader<object>(typeof(object), "members", cascade, optimisticLock: true)
{
    internal override ICollectionOwnerKey? OwnedKey => key;

    internal override bool IsLoadedBy(object session) => false;

    internal override void ThrowIfDisconnected(object owner) { }

    internal override List<object> Load(object owner) =>
        throw new InvalidOperationException("Unexpected collection I/O.");

    internal override ValueTask<List<object>> LoadAsync(
        object owner,
        CancellationToken cancellationToken
    ) => throw new InvalidOperationException("Unexpected collection I/O.");
}
