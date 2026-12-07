using System;
using Microsoft.Extensions.DependencyInjection;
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
        ArgumentNullException.ThrowIfNull(register);

        var options = new TorporOptions();

        configure?.Invoke(options);

        if (!Enum.IsDefined(options.DefaultFlushMode))
        {
            throw new ArgumentOutOfRangeException(
                nameof(configure),
                options.DefaultFlushMode,
                "The default flush mode must be a defined FlushMode value."
            );
        }

        var validateScopes = options.ValidateScopes;
        var defaultFlushMode = options.DefaultFlushMode;

        services.AddSingleton<RootServiceProvider>();
        services.AddSingleton(_ => SessionFactory.Create(provider, register));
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
}
