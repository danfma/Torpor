using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;

namespace Torpor.Hosting;

/// <summary>Adds Torpor to Microsoft dependency injection.</summary>
public static class TorporServiceCollectionExtensions
{
    /// <summary>Adds a singleton session factory and a scoped session.</summary>
    /// <remarks>
    /// Register ITenantResolver scoped with an explicit AOT-safe factory. Its authorized tenant
    /// context must be ready before the first ISession in the scope is resolved. Resolver descriptors
    /// are validated when the singleton factory is created, without resolving the scoped resolver.
    /// </remarks>
    public static IServiceCollection AddTorpor(
        this IServiceCollection services,
        DatabaseProvider provider,
        Action<MappingCatalog> register,
        Action<TorporOptions>? configure = null
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(provider);

        return services.AddTorpor(_ => provider, register, configure);
    }

    /// <summary>Adds a singleton session factory and a scoped session.</summary>
    /// <remarks>
    /// Register ITenantResolver scoped with an explicit AOT-safe factory. Its authorized tenant
    /// context must be ready before the first ISession in the scope is resolved. Register all services
    /// before building the provider; descriptor validation fails closed if a scoped registration
    /// cannot be verified. A non-tenant factory does not require or resolve this port.
    /// </remarks>
    public static IServiceCollection AddTorpor(
        this IServiceCollection services,
        Func<IServiceProvider, DatabaseProvider> provider,
        Action<MappingCatalog> register,
        Action<TorporOptions>? configure = null
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(register);

        if (services.Any(descriptor => descriptor.ServiceType == typeof(TorporRegistration)))
        {
            throw new InvalidOperationException("AddTorpor can only be called once.");
        }

        var options = new TorporOptions();

        configure?.Invoke(options);

        if (!Enum.IsDefined(options.DefaultFlushMode))
        {
#pragma warning disable CA2208 // The invalid value belongs to this option property, not the configure delegate.
            throw new ArgumentOutOfRangeException(
                nameof(TorporOptions.DefaultFlushMode),
                options.DefaultFlushMode,
                "The default flush mode must be a defined FlushMode value."
            );
#pragma warning restore CA2208
        }

        var validateMappingsOnStart = options.ValidateMappingsOnStart;
        var validateScopes = options.ValidateScopes;
        var defaultFlushMode = options.DefaultFlushMode;

        services.AddSingleton<TorporRegistration>();
        services.AddSingleton<RootServiceProvider>();
        services.AddSingleton(serviceProvider =>
        {
            var factory = SessionFactory.Create(provider(serviceProvider), register);

            if (factory.RequiresTenant)
            {
                EnsureScopedTenantResolver(services, serviceProvider);
            }

            return factory;
        });

        if (validateMappingsOnStart)
        {
            services.AddSingleton<IHostedService, TorporStartupValidator>();
        }

        services.AddScoped<ISession>(serviceProvider =>
        {
            var factory = serviceProvider.GetRequiredService<SessionFactory>();

            if (
                (validateScopes || factory.RequiresTenant)
                && ReferenceEquals(
                    serviceProvider,
                    serviceProvider.GetRequiredService<RootServiceProvider>().ServiceProvider
                )
            )
            {
                throw new InvalidOperationException(
                    "ISession must be resolved from a dependency-injection scope, not the root provider."
                );
            }

            var session = factory.RequiresTenant
                ? factory.OpenSession(ResolveTenant(serviceProvider))
                : factory.OpenSession();

            session.FlushMode = defaultFlushMode;

            return session;
        });

        return services;
    }

    private static TenantIdentifier ResolveTenant(IServiceProvider serviceProvider)
    {
        var resolver = serviceProvider.GetService<ITenantResolver>()
            ?? throw new InvalidOperationException(
                "Tenant-enabled AddTorpor requires a scoped ITenantResolver registration."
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

    private static void EnsureScopedTenantResolver(
        IServiceCollection services,
        IServiceProvider serviceProvider
    )
    {
        var resolvers = services
            .Where(descriptor =>
                descriptor.ServiceType == typeof(ITenantResolver) && !descriptor.IsKeyedService
            )
            .ToArray();

        if (
            resolvers.Length == 0
            || resolvers.Any(descriptor => descriptor.Lifetime != ServiceLifetime.Scoped)
            || serviceProvider.GetService<IServiceProviderIsService>() is not { } registrations
            || !registrations.IsService(typeof(ITenantResolver))
        )
        {
            throw new InvalidOperationException(
                "Tenant-enabled AddTorpor requires a verifiable scoped ITenantResolver registration."
            );
        }
    }

    private sealed class RootServiceProvider(IServiceProvider serviceProvider)
    {
        public IServiceProvider ServiceProvider { get; } = serviceProvider;
    }

    private sealed class TorporRegistration;
}
