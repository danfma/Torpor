namespace Torpor.Sessions.MultiTenancy;

/// <summary>Immutable, opt-in tenant isolation at session opening.</summary>
public sealed class TenantIsolation
{
    private TenantIsolation(bool column) => UsesColumn = column;

    internal bool UsesColumn { get; }

    /// <summary>No explicit strategy; TenantId mappings still require column isolation.</summary>
    public static TenantIsolation None { get; } = new(false);

    /// <summary>Require a tenant even when this catalog currently contains only global mappings.</summary>
    public static TenantIsolation Column { get; } = new(true);
}
