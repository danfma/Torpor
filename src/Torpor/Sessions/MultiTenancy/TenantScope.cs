namespace Torpor.Sessions.MultiTenancy;

/// <summary>An explicit global-only scope, never a tenant filter bypass.</summary>
public sealed class TenantScope
{
    private TenantScope() { }

    /// <summary>Gets the explicit global-entity scope.</summary>
    public static TenantScope Global { get; } = new();
}
