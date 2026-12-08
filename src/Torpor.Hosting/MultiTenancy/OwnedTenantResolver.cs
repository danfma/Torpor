using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Hosting.MultiTenancy;

/// <summary>
/// The tenant resolver registration Torpor validated at AddTorpor and the only one it asks.
/// </summary>
/// <remarks>
/// It keeps the captured descriptors and a private key, never a resolver instance. The last scoped
/// descriptor is copied under that key and its public slot becomes an alias of the owned instance,
/// whether or not the catalog ends up requiring a tenant (that is only known once it compiles).
/// </remarks>
internal sealed class OwnedTenantResolver
{
    private readonly ServiceDescriptor[] _captured;
    private readonly object _key = new();

    private OwnedTenantResolver(ServiceDescriptor[] captured) => _captured = captured;

    /// <summary>Refuses captured registrations that are missing or not all scoped.</summary>
    public void EnsureVerifiable()
    {
        if (
            _captured.Length == 0
            || _captured.Any(descriptor => descriptor.Lifetime != ServiceLifetime.Scoped)
        )
        {
            throw new InvalidOperationException(
                "Tenant-enabled AddTorpor requires a verifiable scoped ITenantResolver registration."
            );
        }
    }

    /// <summary>Resolves the tenant of one scope from the owned registration.</summary>
    /// <param name="scope">The scope's service provider.</param>
    /// <returns>The valid tenant.</returns>
    public TenantIdentifier ResolveTenant(IServiceProvider scope)
    {
        var resolver = scope.GetKeyedService<ITenantResolver>(_key)
            ?? throw new InvalidOperationException(
                "Tenant-enabled AddTorpor requires a scoped ITenantResolver registration."
            );

        // Refuse a scope whose public slot no longer forwards to the owned instance: a resolver
        // registered after AddTorpor was never validated, and the application would otherwise
        // read a tenant context that Torpor does not use.
        if (!ReferenceEquals(scope.GetService<ITenantResolver>(), resolver))
        {
            throw new InvalidOperationException(
                "An ITenantResolver registered after AddTorpor replaced the scoped registration Torpor validated. Register the tenant resolver before AddTorpor."
            );
        }

        var tenant = resolver.ResolveTenant();

        if (!tenant.IsValid)
        {
            throw new InvalidOperationException(
                "ITenantResolver must resolve a valid tenant for this scope."
            );
        }

        return tenant;
    }

    /// <summary>Captures the unkeyed resolver descriptors and adopts the last scoped one.</summary>
    /// <param name="services">The services registered so far.</param>
    /// <returns>The owned registration.</returns>
    public static OwnedTenantResolver AdoptFrom(IServiceCollection services)
    {
        var captured = services
            .Where(descriptor =>
                descriptor.ServiceType == typeof(ITenantResolver) && !descriptor.IsKeyedService
            )
            .ToArray();

        var owned = new OwnedTenantResolver(captured);

        if (captured.Length > 0 && owned.CopyOf(captured[^1]) is { } copy)
        {
            services.Add(copy);
            services[services.IndexOf(captured[^1])] = owned.Alias();
        }

        return owned;
    }

    private ServiceDescriptor Alias() =>
        ServiceDescriptor.Scoped<ITenantResolver>(scope =>
            scope.GetRequiredKeyedService<ITenantResolver>(_key)
        );

    private ServiceDescriptor? CopyOf(ServiceDescriptor selected) =>
        selected switch
        {
            { Lifetime: not ServiceLifetime.Scoped } => null,
            { ImplementationFactory: { } factory } =>
                ServiceDescriptor.KeyedScoped<ITenantResolver>(_key, (scope, _) =>
                    (ITenantResolver)factory(scope)
                ),
            { ImplementationType: { } implementationType } => ServiceDescriptor.DescribeKeyed(
                typeof(ITenantResolver),
                _key,
                implementationType,
                ServiceLifetime.Scoped
            ),
            _ => null,
        };
}
