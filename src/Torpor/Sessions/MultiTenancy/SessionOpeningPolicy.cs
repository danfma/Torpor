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

    public SessionOpening OpenGlobal() => new(null, Provider, WriteExecutions);

    public static SessionOpeningPolicy For(
        TenantIsolation options,
        bool hasTenantMappings,
        DatabaseProvider provider,
        WriteExecutionFactory writeExecutions
    ) =>
        options switch
        {
            { ConnectionProvider: { } routes } => new DatabaseOpening(
                provider,
                writeExecutions,
                routes
            ),
            _ when options.Strategy == MultiTenancyStrategy.Column || hasTenantMappings =>
                new ColumnOpening(provider, writeExecutions),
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
