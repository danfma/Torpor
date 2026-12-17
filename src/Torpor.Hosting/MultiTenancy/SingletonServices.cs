using System;
using System.Collections.Generic;
using Microsoft.Extensions.DependencyInjection;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Hosting.MultiTenancy;

/// <summary>
/// The root services as the tenant connection provider's factory sees them: everything but the
/// scoped tenancy services, which a singleton registry of routes must never capture.
/// </summary>
/// <remarks>
/// Refused: <see cref="ITenantResolver"/>, <see cref="ISession"/> and
/// <see cref="IStatelessSession"/>, alone or as an <see cref="IEnumerable{T}"/>, keyed or not, and
/// <see cref="IServiceScopeFactory"/>, whose scope would be gone by the time a route is asked for.
/// Asking for the service provider itself returns this guard, not the root. It is a guard against
/// the obvious mistakes, not a proof: the
/// application's concrete resolver type, or a singleton that itself depends on a scoped service,
/// is the container's to catch (<c>ValidateScopes</c>), since the guard cannot see inside another
/// registration.
/// </remarks>
internal sealed class SingletonServices(IServiceProvider root)
    : IServiceProvider,
        IKeyedServiceProvider
{
    private static readonly Type[] Refused =
    [
        typeof(ITenantResolver),
        typeof(ISession),
        typeof(IStatelessSession),
        typeof(IEnumerable<ITenantResolver>),
        typeof(IEnumerable<ISession>),
        typeof(IEnumerable<IStatelessSession>),
        typeof(IServiceScopeFactory),
    ];

    public object? GetService(Type serviceType)
    {
        EnsureNotScoped(serviceType);

        return IsServiceProvider(serviceType) ? this : root.GetService(serviceType);
    }

    public object? GetKeyedService(Type serviceType, object? serviceKey)
    {
        EnsureNotScoped(serviceType);

        return IsServiceProvider(serviceType)
            ? this
            : Keyed().GetKeyedService(serviceType, serviceKey);
    }

    public object GetRequiredKeyedService(Type serviceType, object? serviceKey)
    {
        EnsureNotScoped(serviceType);

        return IsServiceProvider(serviceType)
            ? this
            : Keyed().GetRequiredKeyedService(serviceType, serviceKey);
    }

    private IKeyedServiceProvider Keyed() =>
        root as IKeyedServiceProvider
        ?? throw new InvalidOperationException("This container does not support keyed services.");

    private static bool IsServiceProvider(Type serviceType) =>
        serviceType == typeof(IServiceProvider) || serviceType == typeof(IKeyedServiceProvider);

    private static void EnsureNotScoped(Type serviceType)
    {
        if (Array.IndexOf(Refused, serviceType) >= 0)
        {
            throw new InvalidOperationException(
                $"A tenant connection provider is built once for the singleton session factory and cannot resolve {serviceType.Name}, which belongs to a scope. ResolveProvider receives the tenant of each session instead."
            );
        }
    }
}
