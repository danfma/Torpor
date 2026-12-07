namespace Torpor.Sessions.MultiTenancy;

/// <summary>Immutable, opt-in tenant isolation at session opening.</summary>
public sealed class MultiTenancy
{
    private MultiTenancy(bool column) => UsesColumn = column;

    internal bool UsesColumn { get; }

    /// <summary>No explicit strategy; TenantId mappings still require column isolation.</summary>
    public static MultiTenancy None { get; } = new(false);

    /// <summary>Require a tenant even when this catalog currently contains only global mappings.</summary>
    public static MultiTenancy Column { get; } = new(true);
}
