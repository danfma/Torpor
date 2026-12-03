using System.Runtime.CompilerServices;
using Torpor.Spikes.SharedKernel;

namespace Torpor.Spikes.AotAccess.Hydration;

/// <summary>
/// Private fields of a generic base class in another assembly: the accessor must name the
/// <b>declaring</b> type, not the derived entity.
/// </summary>
internal static class AggregateRootHydration<TId>
    where TId : struct
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_id")]
    public static extern ref TId Id(AggregateRoot<TId> root);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_version")]
    public static extern ref int Version(AggregateRoot<TId> root);
}
