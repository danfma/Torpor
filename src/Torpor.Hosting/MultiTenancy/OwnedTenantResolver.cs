using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Hosting.MultiTenancy;

/// <summary>
/// The tenant resolver Torpor asks: the registration it validated at AddTorpor, or the factory of
/// <see cref="TorporOptions.TenantResolver"/>.
/// </summary>
/// <remarks>
/// The factory path never depends on descriptor order: a factory and a captured resolver
/// registration are refused together, so exactly one source remains.
/// It keeps the captured descriptors and a private key, never a resolver instance. The last scoped
/// descriptor is copied under that key and its public slot becomes an alias of the owned instance,
/// whether or not the catalog ends up requiring a tenant (that is only known once it compiles).
/// </remarks>
internal sealed class OwnedTenantResolver
{
    private readonly ServiceDescriptor[] _captured;
    private readonly object _key = new();

    private OwnedTenantResolver(ServiceDescriptor[] captured) => _captured = captured;

    /// <summary>Refuses a resolver factory configured next to a captured registration.</summary>
    /// <param name="factory">The factory of the options in effect, or null.</param>
    /// <exception cref="InvalidOperationException">Both sources were configured.</exception>
    public void EnsureSingleSource(Func<IServiceProvider, ITenantResolver>? factory)
    {
        if (factory is not null && _captured.Length > 0)
        {
            throw new InvalidOperationException(
                "Both TorporOptions.TenantResolver and an ITenantResolver registration are configured. Use one: remove the ITenantResolver registration made before AddTorpor, or do not set the factory."
            );
        }
    }

    /// <summary>Refuses a tenant-enabled setup with no resolver source Torpor can verify.</summary>
    /// <param name="factory">The factory of the options in effect, or null.</param>
    public void EnsureVerifiable(Func<IServiceProvider, ITenantResolver>? factory)
    {
        if (factory is not null)
        {
            return;
        }

        if (
            _captured.Length == 0
            || _captured.Any(descriptor => descriptor.Lifetime != ServiceLifetime.Scoped)
        )
        {
            throw new InvalidOperationException(
                "Tenant-enabled AddTorpor requires a verifiable scoped ITenantResolver registration or TorporOptions.TenantResolver."
            );
        }
    }

    /// <summary>Resolves the tenant of one scope.</summary>
    /// <param name="scope">The scope's service provider.</param>
    /// <returns>The valid tenant.</returns>
    public TenantIdentifier ResolveTenant(IServiceProvider scope)
    {
        var factory = FactoryIn(scope);
        var resolver = factory is null
            ? OwnedIn(scope)
            : factory(scope)
                ?? throw new InvalidOperationException(
                    "TorporOptions.TenantResolver returned null: ITenantResolver must resolve a valid tenant for this scope."
                );

        var tenant = resolver.ResolveTenant();

        if (!tenant.IsValid)
        {
            throw new InvalidOperationException(
                "ITenantResolver must resolve a valid tenant for this scope."
            );
        }

        return tenant;
    }

    private ITenantResolver OwnedIn(IServiceProvider scope)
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
                "An ITenantResolver registered after AddTorpor replaced the scoped registration Torpor validated. Register the tenant resolver before AddTorpor, or set TorporOptions.TenantResolver."
            );
        }

        return resolver;
    }

    /// <summary>Captures the unkeyed resolver descriptors and adopts the last scoped one.</summary>
    /// <param name="services">The services registered so far.</param>
    /// <param name="factory">The factory configured at AddTorpor, or null.</param>
    /// <returns>The owned registration.</returns>
    /// <exception cref="InvalidOperationException">A factory and a registration were both configured.</exception>
    public static OwnedTenantResolver AdoptFrom(
        IServiceCollection services,
        Func<IServiceProvider, ITenantResolver>? factory
    )
    {
        var captured = services
            .Where(descriptor =>
                descriptor.ServiceType == typeof(ITenantResolver) && !descriptor.IsKeyedService
            )
            .ToArray();

        var owned = new OwnedTenantResolver(captured);

        owned.EnsureSingleSource(factory);

        if (captured.Length > 0 && owned.CopyOf(captured[^1]) is { } copy)
        {
            services.Add(copy);
            services[services.IndexOf(captured[^1])] = owned.Alias();
        }

        return owned;
    }

    /// <summary>Gets the factory of the options in effect for the container of a scope.</summary>
    /// <param name="scope">A provider of the container.</param>
    /// <returns>The factory, or null.</returns>
    public static Func<IServiceProvider, ITenantResolver>? FactoryIn(IServiceProvider scope) =>
        scope.GetRequiredService<IOptions<TorporOptions>>().Value.TenantResolver;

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
