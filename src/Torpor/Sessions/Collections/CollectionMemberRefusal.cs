using System;

namespace Torpor.Sessions.Collections;

/// <summary>The member refusal whose diagnostic a write guard is about to build.</summary>
[Flags]
internal enum CollectionMemberRefusal
{
    Tenant = 1,
    BackReference = 2,
    Owner = 4,
    Removed = 8,
    All = Tenant | BackReference | Owner | Removed,
}
