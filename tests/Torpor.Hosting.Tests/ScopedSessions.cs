using System;
using Microsoft.Extensions.DependencyInjection;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Hosting.Tests;

/// <summary>Resolves the two session types of one scope in a chosen order.</summary>
internal static class ScopedSessions
{
    /// <summary>Resolves both session types, the stateless one first or last.</summary>
    public static (ISession Session, IStatelessSession Stateless) OpenBoth(
        IServiceProvider scope,
        bool statelessFirst
    )
    {
        if (statelessFirst)
        {
            var stateless = scope.GetRequiredService<IStatelessSession>();

            return (scope.GetRequiredService<ISession>(), stateless);
        }

        var session = scope.GetRequiredService<ISession>();

        return (session, scope.GetRequiredService<IStatelessSession>());
    }

    /// <summary>Resolves one session type and returns its tenant.</summary>
    public static TenantIdentifier? OpenOne(IServiceProvider scope, bool stateless) =>
        stateless
            ? scope.GetRequiredService<IStatelessSession>().TenantIdentifier
            : scope.GetRequiredService<ISession>().TenantIdentifier;

    /// <summary>Resolves both session types and returns their tenants.</summary>
    public static (TenantIdentifier? Session, TenantIdentifier? Stateless) TenantsOfBoth(
        IServiceProvider scope,
        bool statelessFirst
    )
    {
        var (session, stateless) = OpenBoth(scope, statelessFirst);

        return (session.TenantIdentifier, stateless.TenantIdentifier);
    }
}
