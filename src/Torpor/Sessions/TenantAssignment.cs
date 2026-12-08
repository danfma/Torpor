using System;

namespace Torpor.Sessions;

/// <summary>
/// What an ownership check accepts as not assigned yet (ADR-0013, Decision 4). A tenant that is set
/// must always be the session's, on the entity and on every target it holds; the values differ only
/// in what they accept while it is still unset. A check never assigns: only
/// <c>IEntityPersistence.FillTenant</c> does.
/// </summary>
[Flags]
public enum TenantAssignment
{
    /// <summary>Require existing, matching ownership of the entity and of every target it holds.</summary>
    Verify = 0,

    /// <summary>
    /// Accept an entity whose tenant is still unset, provided that the session's tenant can be
    /// assigned to it: the check that precedes an admission, which may still be refused.
    /// </summary>
    AcceptUnset = 1,

    /// <summary>
    /// Accept a held target whose tenant is still unset: a new entity that was not admitted yet.
    /// The flush ownership scan verifies it.
    /// </summary>
    AcceptPendingTargets = 2,
}
