using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Torpor.Sessions;
using Torpor.Sql.Providers;

namespace Torpor.Hosting;

/// <summary>Adds Torpor to Microsoft dependency injection.</summary>
public static class TorporServiceCollectionExtensions
{
    /// <summary>Adds a singleton session factory and a scoped session.</summary>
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
            SessionFactory.Create(provider(serviceProvider), register)
        );

        if (validateMappingsOnStart)
        {
            services.AddSingleton<IHostedService, TorporStartupValidator>();
        }

        services.AddScoped<ISession>(serviceProvider =>
        {
            if (
                validateScopes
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

            var session = serviceProvider.GetRequiredService<SessionFactory>().OpenSession();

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
