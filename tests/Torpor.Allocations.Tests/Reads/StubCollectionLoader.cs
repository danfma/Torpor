using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Mapping;
using Torpor.Sessions.Collections;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>The loader of the sample's lines as the mapping declares them, for a bag the report fills by hand: it loads nothing.</summary>
internal sealed class StubCollectionLoader()
    : CollectionLoader<OrderLine>(typeof(Order), "_lines", Cascade.All | Cascade.DeleteOrphans)
{
    internal override bool IsLoadedBy(object session) => false;

    internal override void ThrowIfDisconnected(object owner) { }

    internal override IList<OrderLine> Load(object owner) => throw new NotSupportedException();

    internal override ValueTask<IList<OrderLine>> LoadAsync(
        object owner,
        CancellationToken cancellationToken
    ) => throw new NotSupportedException();
}
