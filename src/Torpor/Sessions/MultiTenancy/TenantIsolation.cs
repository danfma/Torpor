using System;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>Immutable, opt-in tenant isolation at session opening.</summary>
public sealed class TenantIsolation
{
    private TenantIsolation(
        MultiTenancyStrategy strategy,
        IMultiTenancyConnectionProvider? connectionProvider = null
    )
    {
        Strategy = strategy;
        ConnectionProvider = connectionProvider;
    }

    /// <summary>Gets the strategy this isolation was created with.</summary>
    public MultiTenancyStrategy Strategy { get; }

    /// <summary>Gets the routes of the Database strategy; null for the other strategies.</summary>
    internal IMultiTenancyConnectionProvider? ConnectionProvider { get; }

    /// <summary>No explicit strategy; TenantId mappings still require column isolation.</summary>
    public static TenantIsolation None { get; } = new(MultiTenancyStrategy.None);

    /// <summary>Require a tenant even when this catalog currently contains only global mappings.</summary>
    public static TenantIsolation Column { get; } = new(MultiTenancyStrategy.Column);

    /// <summary>
    /// Routes every tenant session to the provider <paramref name="connectionProvider"/> resolves
    /// for its tenant: a database or a schema per tenant.
    /// </summary>
    /// <remarks>
    /// The factory's own provider becomes the compilation template and the provider of explicit
    /// <see cref="TenantScope.Global"/> sessions; it is never a fallback route. A tenant is always
    /// required, and TenantId mappings add column isolation on top of the route.
    /// </remarks>
    /// <param name="connectionProvider">The trusted, thread-safe registry of routes.</param>
    /// <returns>The isolation options.</returns>
    public static TenantIsolation Database(IMultiTenancyConnectionProvider connectionProvider)
    {
        ArgumentNullException.ThrowIfNull(connectionProvider);

        return new(MultiTenancyStrategy.Database, connectionProvider);
    }
}
