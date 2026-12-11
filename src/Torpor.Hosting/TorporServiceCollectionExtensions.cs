using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Torpor.Diagnostics;
using Torpor.Hosting.MultiTenancy;
using Torpor.Sessions;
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
    /// of the selected resolver. An ITenantResolver registered after AddTorpor cannot change
    /// Torpor's resolver, and resolving ISession then throws InvalidOperationException.
    /// Alternatively set TorporOptions.TenantResolver, a factory called once per scope with the
    /// scope's provider that does not depend on registration order, so a test host can replace it
    /// with services.Configure or PostConfigure after AddTorpor. Setting it together with a
    /// registered ITenantResolver is refused.
    /// Resolver descriptors are validated when the singleton factory is created, without resolving it.
    /// For global operations resolve SessionFactory and explicitly call OpenSession(TenantScope.Global);
    /// the caller owns that session's disposal and flush mode.
    /// With database routing (TorporOptions.TenantIsolation or TenantConnectionProvider) the scope's
    /// tenant is resolved once and its route selected once, when the scope first resolves ISession;
    /// a tenant without a route fails that resolution, never falling back to this provider, which
    /// stays the compilation template and the provider of explicit global sessions. Creating the
    /// factory resolves no route and opens no tenant database.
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
    /// descriptor validation fails closed if a scoped registration cannot be verified, and so
    /// does resolving ISession when an ITenantResolver was registered after AddTorpor. The order rule
    /// does not apply to TorporOptions.TenantResolver, which replaces the registration and is refused
    /// next to one. A non-tenant
    /// factory does not require or resolve this port, though AddTorpor still adopts its registration.
    /// For global operations resolve SessionFactory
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
        var validateSchemaOnStart = options.ValidateSchemaOnStart;
        var validateScopes = options.ValidateScopes;
        var defaultFlushMode = options.DefaultFlushMode;
        var logParameterValues = options.LogParameterValues;
        var traceStatementText = options.TraceStatementText;
        var tenantIsolation = HostedTenantIsolation.From(options);

        if (validateSchemaOnStart && tenantIsolation.RoutesTenants)
        {
            // ArgumentException, as HostedTenantIsolation.From refuses the neighbouring conflict.
            throw new ArgumentException(
                "TorporOptions.ValidateSchemaOnStart validates one database, but database routing sends each tenant to its own: validate each route with SessionFactory.ValidateSchemaAsync(tenant) instead."
            );
        }

        var tenantResolver = OwnedTenantResolver.AdoptFrom(services, options.TenantResolver);

        services.AddOptions<TorporOptions>().Configure(effective => options.CopyTo(effective));

        services.AddSingleton<TorporRegistration>();
        services.AddSingleton<RootServiceProvider>();

        services.AddSingleton(serviceProvider =>
        {
            var factory = SessionFactory.Create(
                provider(serviceProvider),
                register,
                tenantIsolation.For(serviceProvider),
                new SessionDiagnostics
                {
                    LoggerFactory = serviceProvider.GetService<ILoggerFactory>(),
                    LogParameterValues = logParameterValues,
                    TraceStatementText = traceStatementText,
                }
            );

            var resolverFactory = OwnedTenantResolver.FactoryIn(serviceProvider);

            tenantResolver.EnsureSingleSource(resolverFactory);

            if (factory.RequiresTenant)
            {
                tenantResolver.EnsureVerifiable(resolverFactory);
            }

            return factory;
        });

        if (validateMappingsOnStart || validateSchemaOnStart)
        {
            services.AddSingleton<IHostedService>(serviceProvider => new TorporStartupValidator(
                serviceProvider,
                validateSchemaOnStart
            ));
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
                ? factory.OpenSession(tenantResolver.ResolveTenant(serviceProvider))
                : factory.OpenSession();

            session.FlushMode = defaultFlushMode;

            return session;
        });

        return services;
    }

    private sealed class RootServiceProvider(IServiceProvider serviceProvider)
    {
        public IServiceProvider ServiceProvider { get; } = serviceProvider;
    }

    private sealed class TorporRegistration;
}
