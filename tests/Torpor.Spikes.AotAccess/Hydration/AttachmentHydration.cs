using System.Runtime.CompilerServices;
using Torpor.Spikes.Ordering;

namespace Torpor.Spikes.AotAccess.Hydration;

/// <summary>Generic entity: accessors declared on a generic class, as the .NET 9+ rules require.</summary>
internal static class AttachmentHydration<TContent>
{
    [UnsafeAccessor(UnsafeAccessorKind.Constructor)]
    public static extern Attachment<TContent> Create();

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_content")]
    public static extern ref TContent Content(Attachment<TContent> attachment);
}
