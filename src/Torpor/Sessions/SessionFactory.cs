using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Diagnostics;
using Torpor.Sessions.Connections;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Writes;
using Torpor.Sql.Enums;
using Torpor.Sql.Providers;

namespace Torpor.Sessions;

/// <summary>
/// Opens sessions over one database provider and one frozen set of mappings. Build it once at
/// startup and share it: it is immutable after construction and thread-safe.
/// </summary>
/// <remarks>
/// Mapping TenantId on any entity makes tenant-at-open mandatory. Unmarked entities remain global:
/// applications must mark every tenant-owned entity. Native scalar/DTO SQL and ExecuteUpdate remain
/// trusted, unfiltered escape hatches. Generated criteria and association loads bind mandatory
/// tenant predicates; loaded association targets and in-memory cascade members verify ownership.
/// </remarks>
public sealed class SessionFactory
{
    private readonly CompiledCatalog _catalog;
    private readonly SessionOpeningPolicy _opening;
    private readonly StatementObserver _observer;

    private SessionFactory(
        DatabaseProvider provider,
        CompiledCatalog catalog,
        WriteExecutionFactory writeExecutions,
        TenantIsolation tenantIsolation,
        SessionDiagnostics diagnostics
    )
    {
        Provider = provider;
        _catalog = catalog;
        _observer = StatementObserver.For(diagnostics, provider);
        _opening = SessionOpeningPolicy.For(
            tenantIsolation,
            catalog.HasTenantMappings,
            provider,
            writeExecutions
        );
    }

    /// <summary>
    /// Gets the provider the mappings were compiled for. Sessions talk to it, except under
    /// <see cref="TenantIsolation.Database"/>: there it is only the compilation template and the
    /// provider of explicit <see cref="TenantScope.Global"/> sessions, and each tenant session
    /// talks to the provider of its route. It is never a fallback for a tenant without a route.
    /// </summary>
    public DatabaseProvider Provider { get; }

    /// <summary>
    /// Gets how the factory's sessions report their statements (ADR-0028): the logger factory and
    /// the opt-ins it was built with; <see cref="SessionDiagnostics.None"/> by default.
    /// </summary>
    public SessionDiagnostics Diagnostics => _observer.Diagnostics;

    /// <summary>
    /// Gives the DDL of the factory's enum columns with the provider's dialect: every native
    /// <c>CREATE TYPE</c>, then every check constraint that keeps an enum column to the values its
    /// mapping accepts (ADR-0021, Decision 9). Torpor runs none of it; the application's migrations do.
    /// </summary>
    /// <returns>The statements, types first, in a stable order.</returns>
    /// <exception cref="InvalidOperationException">Two columns declare one native type or constraint differently.</exception>
    public IReadOnlyList<EnumDdlStatement> EnumDdl() =>
        EnumDdlScript.For(_catalog.EnumColumns, Provider.Dialect);

    /// <summary>Gets whether opening requires an explicit tenant.</summary>
    public bool RequiresTenant => _opening.RequiresTenant;

    /// <summary>Opens a session. The session opens its connection on first use.</summary>
    /// <returns>The session; dispose it to release its connection.</returns>
    public ISession OpenSession() => Open(_opening.OpenWithoutTenant());

    /// <summary>Opens a session bound to one tenant.</summary>
    /// <remarks>
    /// Under <see cref="TenantIsolation.Database"/> the tenant's route is resolved here, once, and
    /// validated before the session exists; the session keeps that provider until it is disposed.
    /// Opening sends nothing to the database.
    /// </remarks>
    /// <param name="tenant">The immutable tenant scope.</param>
    /// <returns>The session.</returns>
    /// <exception cref="ArgumentException">The tenant identifier is invalid.</exception>
    /// <exception cref="InvalidOperationException">
    /// The factory has no isolation mechanism, or the tenant has no route, or its route does not
    /// share the dialect and binder instances of <see cref="Provider"/>.
    /// </exception>
    public ISession OpenSession(TenantIdentifier tenant) => Open(_opening.OpenForTenant(tenant));

    /// <summary>Opens an explicit global-only session.</summary>
    /// <param name="scope">The global scope.</param>
    /// <returns>The session.</returns>
    public ISession OpenSession(TenantScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return Open(_opening.OpenGlobal());
    }

    /// <summary>
    /// Starts a builder that opens sessions with options, among them a connection and a transaction
    /// the application supplies (ADR-0018).
    /// </summary>
    /// <returns>A new builder.</returns>
    public SessionBuilder WithOptions() => new(this);

    internal ISession Open(
        DbConnection? connection,
        DbTransaction? transaction,
        TenantSelection tenant
    )
    {
        if (connection is null && transaction is null)
        {
            return Open(tenant.OpenWith(_opening), OwnedBySession.Instance);
        }

        if (connection is null || transaction is null)
        {
            throw new InvalidOperationException(
                "Supply both the connection and its transaction: a session never runs on a borrowed connection without the transaction it belongs to."
            );
        }

        return OpenSupplied(connection, transaction, tenant);
    }

    private Session OpenSupplied(
        DbConnection connection,
        DbTransaction transaction,
        TenantSelection tenant
    )
    {
        _opening.EnsureAcceptsSuppliedConnection();

        var opening = tenant.OpenWith(_opening);

        SuppliedConnectionRules.EnsureUsable(opening.Provider, connection, transaction);

        return Open(opening, new SuppliedByApplication(connection, transaction));
    }

    private Session Open(SessionOpening opening) => Open(opening, OwnedBySession.Instance);

    private Session Open(SessionOpening opening, SessionOwnership ownership) =>
        new(
            opening.Provider,
            _catalog,
            opening.WriteExecutions,
            ownership,
            _observer,
            opening.Tenant
        );

    /// <summary>
    /// Builds a factory: registers the mappings, freezes them, verifies each against its entity and
    /// renders its SQL with the provider's dialect. Unless the provider's
    /// <see cref="DatabaseProvider.WriteBatching"/> is <see cref="WriteBatching.None"/>, it also
    /// calls <see cref="System.Data.Common.DbDataSource.CreateConnection"/> on the provider's data
    /// source once per provider instance (shared across factories), to read
    /// <see cref="System.Data.Common.DbConnection.CanCreateBatch"/>, and
    /// disposes that connection without ever opening it, so building a factory sends nothing to
    /// the database.
    /// </summary>
    /// <param name="provider">The database provider.</param>
    /// <param name="register">
    /// Registers the mappings, usually the generated <c>TorporMappings.AddTo</c>. The catalog it
    /// receives is copied afterwards, so registering into it later has no effect on this factory.
    /// </param>
    /// <returns>The factory.</returns>
    /// <exception cref="InvalidOperationException">An entity is registered more than once.</exception>
    /// <exception cref="AggregateException">One or more mappings do not match their entity.</exception>
    public static SessionFactory Create(
        DatabaseProvider provider,
        Action<MappingCatalog> register
    ) => Create(provider, register, TenantIsolation.None);

    /// <summary>Builds a factory with explicit tenant isolation options.</summary>
    /// <remarks>
    /// With <see cref="TenantIsolation.Database"/> the mappings are still registered, verified and
    /// rendered once, against <paramref name="provider"/>; no route is resolved and no tenant
    /// database is contacted here.
    /// </remarks>
    /// <param name="provider">The database provider.</param>
    /// <param name="register">Registers the mappings.</param>
    /// <param name="tenantIsolation">The immutable isolation options.</param>
    /// <returns>The factory.</returns>
    public static SessionFactory Create(
        DatabaseProvider provider,
        Action<MappingCatalog> register,
        TenantIsolation tenantIsolation
    ) => Create(provider, register, tenantIsolation, SessionDiagnostics.None);

    /// <summary>
    /// Builds a factory with explicit tenant isolation and diagnostics options: the logger of the
    /// statement log and its opt-ins (ADR-0028). Tracing and metrics need no option; they report to
    /// any listener of the <c>Torpor</c> activity source or meter.
    /// </summary>
    /// <param name="provider">The database provider.</param>
    /// <param name="register">Registers the mappings.</param>
    /// <param name="tenantIsolation">The immutable isolation options.</param>
    /// <param name="diagnostics">How the factory's sessions report their statements.</param>
    /// <returns>The factory.</returns>
    public static SessionFactory Create(
        DatabaseProvider provider,
        Action<MappingCatalog> register,
        TenantIsolation tenantIsolation,
        SessionDiagnostics diagnostics
    )
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(tenantIsolation);
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(register);

        var registrations = new MappingCatalog();

        register(registrations);

        return new SessionFactory(
            provider,
            CompiledCatalog.Compile(registrations, provider),
            WriteExecutionFactory.Create(provider),
            tenantIsolation,
            diagnostics
        );
    }
}
