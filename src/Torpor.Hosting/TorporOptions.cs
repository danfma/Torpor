using System;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Hosting;

/// <summary>Controls sessions opened by the hosting integration.</summary>
public sealed class TorporOptions
{
    /// <summary>
    /// Gets or sets whether mappings are compiled and verified when the host starts. The default is
    /// <see langword="true"/>.
    /// </summary>
    public bool ValidateMappingsOnStart { get; set; } = true;

    /// <summary>
    /// Gets or sets whether the host compares the mappings with the database when it starts
    /// (<c>SessionFactory.ValidateSchemaAsync</c>, ADR-0029), so a mismatch fails startup with a
    /// <c>SchemaValidationException</c> listing every one. The default is <see langword="false"/>:
    /// nothing is sent to the database at startup. It runs whether or not
    /// <see cref="ValidateMappingsOnStart"/> is set. Database routing
    /// (<c>TenantIsolation.Database</c> or <see cref="TenantConnectionProvider"/>) refuses it at
    /// AddTorpor: startup cannot know which routes to validate, so validate each one with
    /// <c>ValidateSchemaAsync(tenant)</c>.
    /// </summary>
    /// <remarks>
    /// The check runs in the <c>StartingAsync</c> of a lifecycle service, which with the default
    /// sequential start (<c>HostOptions.ServicesStartConcurrently = false</c>) comes before any
    /// hosted service's <c>StartAsync</c>: migrate the schema before the host runs, or in an
    /// <c>IHostedLifecycleService.StartingAsync</c> registered before AddTorpor. An
    /// application that migrates in an ordinary hosted service fails startup with this option on.
    /// </remarks>
    public bool ValidateSchemaOnStart { get; set; }

    /// <summary>
    /// Gets or sets whether resolving a session from the root provider is rejected. The default is
    /// <see langword="true"/>.
    /// Tenant-enabled factories always reject root resolution, even when this option is false.
    /// </summary>
    public bool ValidateScopes { get; set; } = true;

    /// <summary>Gets or sets the flush mode assigned to each newly opened scoped session.</summary>
    public FlushMode DefaultFlushMode { get; set; } = FlushMode.Auto;

    /// <summary>
    /// Gets or sets whether the statement log shows parameter values
    /// (<see cref="Torpor.Diagnostics.SessionDiagnostics.LogParameterValues"/>). The default is
    /// <see langword="false"/>: values are masked. The log itself uses the container's
    /// <c>ILoggerFactory</c>, category <c>Torpor.Statements</c>, when one is registered (ADR-0028).
    /// </summary>
    public bool LogParameterValues { get; set; }

    /// <summary>
    /// Gets or sets whether a statement's activity carries its text, <c>db.query.text</c>
    /// (<see cref="Torpor.Diagnostics.SessionDiagnostics.TraceStatementText"/>). The default is
    /// <see langword="false"/>.
    /// </summary>
    public bool TraceStatementText { get; set; }

    /// <summary>
    /// Gets or sets isolation passed to the session factory. TenantId mappings require a tenant
    /// even with None; Column also requires one for catalogs containing only global mappings;
    /// <c>TenantIsolation.Database(registry)</c> routes each session a scope opens to its tenant's
    /// provider, and the provider given to AddTorpor is then only the compilation template and the
    /// provider of explicit global sessions.
    /// </summary>
    public TenantIsolation TenantIsolation { get; set; } = TenantIsolation.None;

    /// <summary>
    /// Gets or sets a factory of the tenant connection provider, for database (or schema) routing
    /// whose routes come from the container. Setting it selects
    /// <see cref="MultiTenancyStrategy.Database"/>; leave <see cref="TenantIsolation"/> at None.
    /// A registry that exists before the container is built needs no factory: assign
    /// <c>TenantIsolation.Database(registry)</c> to <see cref="TenantIsolation"/> instead.
    /// </summary>
    /// <remarks>
    /// Called once, when the singleton session factory is created (at host start with
    /// <see cref="ValidateMappingsOnStart"/>), with the root services. It builds the registry only:
    /// no route is resolved and no tenant database is contacted then. The services it receives
    /// refuse <see cref="ITenantResolver"/>, <see cref="ISession"/> and
    /// <see cref="IStatelessSession"/> (also as enumerables) and the scope factory; each session's
    /// tenant reaches the registry as the argument of <c>ResolveProvider</c>. That guards against
    /// the obvious mistakes only: a concrete resolver
    /// type, or a singleton that itself depends on a scoped service, is not detected here, so
    /// build the container with scope validation.
    /// </remarks>
    public Func<
        IServiceProvider,
        IMultiTenancyConnectionProvider
    >? TenantConnectionProvider { get; set; }

    /// <summary>
    /// Gets or sets a factory of the <see cref="ITenantResolver"/> Torpor asks for each scope's
    /// tenant, instead of a resolver registered in the container before AddTorpor.
    /// </summary>
    /// <remarks>
    /// Called once per scope, when the scope first resolves <see cref="ISession"/> or
    /// <see cref="IStatelessSession"/>, with that scope's provider; the resolver it returns is
    /// asked for the tenant once per scope once it yields a valid one, and both session types of
    /// the scope share that tenant. A failed resolution is not kept: the next one in the scope
    /// calls the factory again. The resolver must not resolve a session itself. It must be an
    /// explicit AOT-safe factory. Returning null, or a resolver that yields an invalid tenant,
    /// fails that resolution. The factory does not depend on registration order: set it together
    /// with a scoped <see cref="ITenantResolver"/> registration and AddTorpor refuses both. It is
    /// read through <c>IOptions&lt;TorporOptions&gt;</c> when the session factory is created, so
    /// <c>services.Configure</c> or <c>PostConfigure</c> applied after AddTorpor (an integration
    /// test host) replaces it; the other options are read at AddTorpor. A catalog without tenant
    /// scoping never calls it, but setting it together with a registered
    /// <see cref="ITenantResolver"/> is still refused. It is also never called for the root
    /// provider or for explicit <c>TenantScope.Global</c> sessions.
    /// </remarks>
    public Func<IServiceProvider, ITenantResolver>? TenantResolver { get; set; }

    internal void CopyTo(TorporOptions target)
    {
        target.ValidateMappingsOnStart = ValidateMappingsOnStart;
        target.ValidateSchemaOnStart = ValidateSchemaOnStart;
        target.ValidateScopes = ValidateScopes;
        target.DefaultFlushMode = DefaultFlushMode;
        target.LogParameterValues = LogParameterValues;
        target.TraceStatementText = TraceStatementText;
        target.TenantIsolation = TenantIsolation;
        target.TenantConnectionProvider = TenantConnectionProvider;
        target.TenantResolver = TenantResolver ?? target.TenantResolver;
    }
}
