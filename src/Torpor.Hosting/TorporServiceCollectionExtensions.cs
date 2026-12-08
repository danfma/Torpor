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
    /// context must be ready before the first ISession in the scope is resolved. Register the resolver
    /// before AddTorpor, which snapshots its descriptors and owns a private scoped registration
    /// of the selected resolver. Later public registrations cannot change Torpor's resolver.
    /// Resolver descriptors are validated when the singleton factory is created, without resolving it.
    /// For global operations resolve SessionFactory and explicitly call OpenSession(TenantScope.Global);
    /// the caller owns that session's disposal and flush mode.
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
    /// context must be ready before the first ISession in the scope is resolved. Register the resolver
    /// before AddTorpor, which owns a private scoped registration of the selected descriptor;
    /// descriptor validation fails closed if a scoped registration cannot be verified. A non-tenant
    /// factory does not require or resolve this port. For global operations resolve SessionFactory
    /// and call OpenSession(TenantScope.Global), disposing that session explicitly.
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
        var tenantIsolation = options.TenantIsolation;

        ArgumentNullException.ThrowIfNull(tenantIsolation);

        var resolvers = services
            .Where(descriptor =>
                descriptor.ServiceType == typeof(ITenantResolver) && !descriptor.IsKeyedService
            )
            .ToArray();

        var resolverKey = new object();

        RegisterOwnedTenantResolver(services, resolvers, resolverKey);

        services.AddSingleton<TorporRegistration>();
        services.AddSingleton<RootServiceProvider>();
        services.AddSingleton(serviceProvider =>
        {
            var factory = SessionFactory.Create(
                provider(serviceProvider),
                register,
                tenantIsolation
            );

            if (factory.RequiresTenant)
            {
                EnsureScopedTenantResolver(resolvers);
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
                ? factory.OpenSession(ResolveTenant(serviceProvider, resolverKey))
                : factory.OpenSession();

            session.FlushMode = defaultFlushMode;

            return session;
        });

        return services;
    }

    private static void RegisterOwnedTenantResolver(
        IServiceCollection services,
        ServiceDescriptor[] resolvers,
        object resolverKey
    )
    {
        if (resolvers.Length == 0 || resolvers[^1].Lifetime != ServiceLifetime.Scoped)
        {
            return;
        }

        var selected = resolvers[^1];

        if (selected.ImplementationFactory is { } factory)
        {
            services.AddKeyedScoped<ITenantResolver>(resolverKey, (scope, _) =>
                (ITenantResolver)factory(scope)
            );
        }
        else if (selected.ImplementationType is { } implementationType)
        {
            services.Add(
                ServiceDescriptor.DescribeKeyed(
                    typeof(ITenantResolver),
                    resolverKey,
                    implementationType,
                    ServiceLifetime.Scoped
                )
            );
        }
        else
        {
            return;
        }

        // Keep the original public slot as an alias of the owned scoped instance. Torpor itself
        // only resolves the private key, even when another public registration shadows this slot.
        services[services.IndexOf(selected)] = ServiceDescriptor.Scoped<ITenantResolver>(scope =>
            scope.GetRequiredKeyedService<ITenantResolver>(resolverKey)
        );
    }

    private static TenantIdentifier ResolveTenant(
        IServiceProvider serviceProvider,
        object resolverKey
    )
    {
        var resolver = serviceProvider.GetKeyedService<ITenantResolver>(resolverKey)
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

    private static void EnsureScopedTenantResolver(ServiceDescriptor[] resolvers)
    {
        if (
            resolvers.Length == 0
            || resolvers.Any(descriptor => descriptor.Lifetime != ServiceLifetime.Scoped)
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
