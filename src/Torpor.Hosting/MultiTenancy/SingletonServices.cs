using System;
using Microsoft.Extensions.DependencyInjection;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Hosting.MultiTenancy;

/// <summary>
/// The root services as the tenant connection provider's factory sees them: everything but the
/// scoped tenancy services, which a singleton registry of routes must never capture.
/// </summary>
/// <remarks>
/// The refusal covers direct resolution, with or without the container's own scope validation. A
/// singleton that itself depends on a scoped service is the container's to catch
/// (<c>ValidateScopes</c>).
/// </remarks>
internal sealed class SingletonServices(IServiceProvider root)
    : IServiceProvider,
        IKeyedServiceProvider
{
    public object? GetService(Type serviceType)
    {
        EnsureNotScopedTenancy(serviceType);

        return root.GetService(serviceType);
    }

    public object? GetKeyedService(Type serviceType, object? serviceKey)
    {
        EnsureNotScopedTenancy(serviceType);

        return Keyed().GetKeyedService(serviceType, serviceKey);
    }

    public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
    {
        EnsureNotScopedTenancy(serviceType);

        return Keyed().GetRequiredKeyedService(serviceType, serviceKey);
    }

    private IKeyedServiceProvider Keyed() =>
        root as IKeyedServiceProvider
        ?? throw new InvalidOperationException("This container does not support keyed services.");

    private static void EnsureNotScopedTenancy(Type serviceType)
    {
        if (serviceType == typeof(ITenantResolver) || serviceType == typeof(ISession))
        {
            throw new InvalidOperationException(
                $"A tenant connection provider is built once for the singleton session factory and cannot resolve the scoped {serviceType.Name}. ResolveProvider receives the tenant of each session instead."
            );
        }
    }
}
