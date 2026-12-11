using System;
using Torpor.Sessions.Writes;
using Torpor.Sql.Providers;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>The opening contract selected once from the frozen catalog.</summary>
internal abstract class SessionOpeningPolicy
{
    protected SessionOpeningPolicy(DatabaseProvider provider, WriteExecutionFactory writeExecutions)
    {
        Provider = provider;
        WriteExecutions = writeExecutions;
    }

    protected DatabaseProvider Provider { get; }

    protected WriteExecutionFactory WriteExecutions { get; }

    public abstract bool RequiresTenant { get; }

    public abstract SessionOpening OpenWithoutTenant();

    public abstract SessionOpening OpenForTenant(TenantIdentifier tenant);

    /// <summary>
    /// Refuses a supplied connection where it cannot be honoured (ADR-0018, Decision 7); called
    /// before any tenant is resolved.
    /// </summary>
    public virtual void EnsureAcceptsSuppliedConnection() { }

    public SessionOpening OpenGlobal() => new(null, Provider, WriteExecutions);

    /// <summary>The provider schema validation reads without a tenant (ADR-0029, Decision 7): the factory's.</summary>
    /// <returns>The provider.</returns>
    public virtual DatabaseProvider SchemaProvider() => Provider;

    /// <summary>The provider schema validation reads for a tenant: only database routing has one per tenant.</summary>
    /// <param name="tenant">The tenant.</param>
    /// <returns>The provider of the tenant's route.</returns>
    /// <exception cref="InvalidOperationException">The factory routes no tenant.</exception>
    public virtual DatabaseProvider SchemaProvider(TenantIdentifier tenant) =>
        throw new InvalidOperationException(
            "The factory does not route tenants to databases (TenantIsolation.Database), so its schema is one database: call ValidateSchemaAsync() without a tenant."
        );

    public static SessionOpeningPolicy For(
        TenantIsolation options,
        bool hasTenantMappings,
        DatabaseProvider provider,
        WriteExecutionFactory writeExecutions
    ) =>
        options.Strategy switch
        {
            MultiTenancyStrategy.Database => new DatabaseOpening(
                provider,
                writeExecutions,
                options.ConnectionProvider
                    ?? throw new InvalidOperationException(
                        "The Database strategy has no connection provider."
                    )
            ),
            MultiTenancyStrategy.Column => new ColumnOpening(provider, writeExecutions),
            _ when hasTenantMappings => new ColumnOpening(provider, writeExecutions),
            _ => new GlobalOpening(provider, writeExecutions),
        };

    protected static void EnsureValid(TenantIdentifier tenant)
    {
        if (!tenant.IsValid)
        {
            throw new ArgumentException(
                "A tenant identifier must be a nonempty Guid.",
                nameof(tenant)
            );
        }
    }
}
