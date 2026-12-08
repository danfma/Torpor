using System;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions;

/// <summary>
/// What a <see cref="SessionBuilder"/> holds about the tenant: none, one tenant, or the global
/// scope. It maps to the matching opening of <see cref="SessionOpeningPolicy"/> in one place.
/// </summary>
internal readonly record struct TenantSelection
{
    private readonly TenantIdentifier _tenant;
    private readonly Kind _kind;

    private TenantSelection(Kind kind, TenantIdentifier tenant)
    {
        _kind = kind;
        _tenant = tenant;
    }

    private enum Kind
    {
        None,
        Tenant,
        Global,
    }

    /// <summary>Gets the selection of a builder that was told nothing.</summary>
    public static TenantSelection None => default;

    /// <summary>Selects one tenant.</summary>
    /// <param name="tenant">The tenant identifier.</param>
    /// <returns>The selection.</returns>
    public static TenantSelection Of(TenantIdentifier tenant) => new(Kind.Tenant, tenant);

    /// <summary>Selects the explicit global scope.</summary>
    /// <returns>The selection.</returns>
    public static TenantSelection Global() => new(Kind.Global, default);

    /// <summary>Opens what this selection stands for, through the factory's policy.</summary>
    /// <param name="policy">The factory's opening policy.</param>
    /// <returns>The opening.</returns>
    public SessionOpening OpenWith(SessionOpeningPolicy policy) =>
        _kind switch
        {
            Kind.Tenant => policy.OpenForTenant(_tenant),
            Kind.Global => policy.OpenGlobal(),
            Kind.None => policy.OpenWithoutTenant(),
            _ => throw new ArgumentOutOfRangeException(nameof(policy), _kind, "Unknown selection."),
        };
}
