using System;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Hosting.MultiTenancy;

/// <summary>
/// The isolation the hosted factory is created with: the options' fixed value, or database routing
/// through a connection provider built once from the root services.
/// </summary>
internal sealed class HostedTenantIsolation
{
    private readonly TenantIsolation _configured;
    private readonly Func<IServiceProvider, IMultiTenancyConnectionProvider>? _connectionProvider;

    private HostedTenantIsolation(
        TenantIsolation configured,
        Func<IServiceProvider, IMultiTenancyConnectionProvider>? connectionProvider
    )
    {
        _configured = configured;
        _connectionProvider = connectionProvider;
    }

    /// <summary>Gets whether the factory will route each tenant to its own database or schema.</summary>
    public bool RoutesTenants =>
        _connectionProvider is not null || _configured.Strategy == MultiTenancyStrategy.Database;

    /// <summary>Gets the isolation of the singleton factory being created.</summary>
    /// <param name="root">The root provider the singleton factory is created from.</param>
    /// <returns>The isolation options.</returns>
    public TenantIsolation For(IServiceProvider root)
    {
        if (_connectionProvider is null)
        {
            return _configured;
        }

        var routes = _connectionProvider(new SingletonServices(root))
            ?? throw new InvalidOperationException(
                "TorporOptions.TenantConnectionProvider returned null instead of a tenant connection provider."
            );

        return TenantIsolation.Database(routes);
    }

    /// <summary>Captures the options' isolation at AddTorpor.</summary>
    /// <param name="options">The configured options.</param>
    /// <returns>The captured isolation.</returns>
    /// <exception cref="ArgumentException">
    /// Both a connection provider factory and an explicit isolation were configured.
    /// </exception>
    public static HostedTenantIsolation From(TorporOptions options)
    {
        ArgumentNullException.ThrowIfNull(options.TenantIsolation);

        if (
            options.TenantConnectionProvider is not null
            && options.TenantIsolation.Strategy != MultiTenancyStrategy.None
        )
        {
            throw new ArgumentException(
                "Configure either TorporOptions.TenantIsolation or TorporOptions.TenantConnectionProvider, not both: the connection provider already selects database routing."
            );
        }

        return new(options.TenantIsolation, options.TenantConnectionProvider);
    }
}
