using System;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>The opening contract selected once from the frozen catalog.</summary>
internal abstract class SessionOpeningPolicy
{
    public abstract bool RequiresTenant { get; }

    public abstract TenantIdentifier? OpenWithoutTenant();

    public abstract TenantIdentifier OpenForTenant(TenantIdentifier tenant);

    public static SessionOpeningPolicy For(bool hasTenantMappings) =>
        hasTenantMappings ? ColumnOpening.Instance : GlobalOpening.Instance;

    protected static void Validate(TenantIdentifier tenant) => TenantIdentifier.From(tenant.Value);
}

internal sealed class ColumnOpening : SessionOpeningPolicy
{
    private ColumnOpening() { }

    public static ColumnOpening Instance { get; } = new();

    public override bool RequiresTenant => true;

    public override TenantIdentifier? OpenWithoutTenant() =>
        throw new InvalidOperationException(
            "A tenant is required. Use OpenSession(tenant) or an explicit TenantScope.Global."
        );

    public override TenantIdentifier OpenForTenant(TenantIdentifier tenant)
    {
        Validate(tenant);

        return tenant;
    }
}

internal sealed class GlobalOpening : SessionOpeningPolicy
{
    private GlobalOpening() { }

    public static GlobalOpening Instance { get; } = new();

    public override bool RequiresTenant => false;

    public override TenantIdentifier? OpenWithoutTenant() => null;

    public override TenantIdentifier OpenForTenant(TenantIdentifier tenant)
    {
        Validate(tenant);

        throw new InvalidOperationException("This factory has no tenant isolation mechanism.");
    }
}
