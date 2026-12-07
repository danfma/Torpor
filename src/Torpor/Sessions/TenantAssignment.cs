namespace Torpor.Sessions;

/// <summary>Whether ownership may be assigned when admitting a new entity.</summary>
public enum TenantAssignment
{
    /// <summary>Require existing, matching ownership without changing the entity.</summary>
    Verify,

    /// <summary>Fill an unset tenant when admitting an entity for persistence.</summary>
    Fill,
}
