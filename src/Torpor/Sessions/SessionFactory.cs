using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions.Connections;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Stateless;
using Torpor.Sessions.Writes;
using Torpor.Sql.Enums;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;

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
    /// <returns>
    /// The statements in a stable order: the types first, those without a schema before the others,
    /// then by schema and name; then the constraints, by table in the same way.
    /// </returns>
    /// <exception cref="InvalidOperationException">Two columns declare one native type or constraint differently.</exception>
    public IReadOnlyList<EnumDdlStatement> EnumDdl() =>
        EnumDdlScript.For(_catalog.EnumColumns, Provider.Dialect);

    /// <summary>
    /// The script that creates, in an empty schema, the schemas, types, tables, constraints and
    /// indexes the factory's mappings need (ADR-0040). Text only: no connection is opened and
    /// nothing runs. What the mappings do not say (lengths, unique constraints, defaults, query
    /// indexes) is for the application to add.
    /// </summary>
    /// <returns>The script; its <see cref="object.ToString"/> is the text to review and keep.</returns>
    /// <exception cref="InvalidOperationException">
    /// The dialect cannot write one, or the mappings hold what a script cannot say; the message
    /// lists every problem.
    /// </exception>
    public SchemaCreationScript GenerateSchemaCreationScript() =>
        _catalog.CreationScript(Provider.Dialect);

    /// <summary>
    /// Compares the factory's mappings with its database (ADR-0029): every mapped table and
    /// column, its type and nullability, the version columns (<c>xmin</c> included), the enum
    /// types and check constraints of ADR-0021, and the columns no mapping writes that an insert
    /// would need. It opens one connection from <see cref="Provider"/>, reads the catalog, and
    /// sends nothing else; building the factory never does this.
    /// </summary>
    /// <remarks>
    /// Every failure, a refusal included, faults the returned task; none is thrown before it. The join
    /// table of a many-to-many collection is compared by its columns, their types and nullability;
    /// its primary key, foreign keys and index are not.
    /// </remarks>
    /// <param name="cancellationToken">Cancels the catalog reads.</param>
    /// <returns>A task that completes when the database matches.</returns>
    /// <exception cref="SchemaValidationException">
    /// The database does not match: <see cref="SchemaValidationException.Mismatches"/> lists every
    /// mismatch found, not only the first.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// The provider has no <see cref="DatabaseProvider.SchemaReader"/>, or the factory routes each
    /// tenant to its own database (<see cref="TenantIsolation.Database"/>): validate each route
    /// with <see cref="ValidateSchemaAsync(TenantIdentifier, CancellationToken)"/> instead.
    /// </exception>
    public async Task ValidateSchemaAsync(CancellationToken cancellationToken = default) =>
        await ValidateSchemaAsync(_opening.SchemaProvider(), cancellationToken)
            .ConfigureAwait(false);

    /// <summary>
    /// Compares the factory's mappings with the database or schema a tenant's route reaches
    /// (<see cref="TenantIsolation.Database"/>, ADR-0029, Decision 7), as
    /// <see cref="ValidateSchemaAsync(CancellationToken)"/> does for the factory's own database. The
    /// route is resolved and checked as <see cref="OpenSession(TenantIdentifier)"/> does.
    /// </summary>
    /// <param name="tenant">The tenant whose route is validated.</param>
    /// <param name="cancellationToken">Cancels the catalog reads.</param>
    /// <returns>A task that completes when the route's database matches.</returns>
    /// <exception cref="SchemaValidationException">The route's database does not match; every mismatch is listed.</exception>
    /// <exception cref="ArgumentException">The tenant identifier is invalid.</exception>
    /// <exception cref="InvalidOperationException">
    /// The factory does not route tenants, the tenant has no route or an incompatible one, or the
    /// route's provider has no <see cref="DatabaseProvider.SchemaReader"/>.
    /// </exception>
    public async Task ValidateSchemaAsync(
        TenantIdentifier tenant,
        CancellationToken cancellationToken = default
    ) =>
        await ValidateSchemaAsync(_opening.SchemaProvider(tenant), cancellationToken)
            .ConfigureAwait(false);

    private async Task ValidateSchemaAsync(
        DatabaseProvider provider,
        CancellationToken cancellationToken
    )
    {
        var reader = provider.SchemaReader
            ?? throw new InvalidOperationException(
                "The database provider has no SchemaReader, so its schema cannot be validated; NpgsqlProvider.Create sets one."
            );

        DatabaseSchema schema;

        var connection = await provider
            .DataSource.OpenConnectionAsync(cancellationToken)
            .ConfigureAwait(false);

        await using (connection.ConfigureAwait(false))
        {
            schema = await reader
                .ReadAsync(connection, _catalog.NamedSchemas(), cancellationToken)
                .ConfigureAwait(false);
        }

        var mismatches = _catalog.CompareSchema(schema, reader);

        if (mismatches.Count > 0)
        {
            throw new SchemaValidationException(mismatches);
        }
    }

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

    /// <summary>
    /// Opens a stateless session (ADR-0033), which keeps no identity map and sends every write at
    /// once. As <see cref="OpenSession()"/>, it sends nothing to the database and opens its
    /// connection on first use.
    /// </summary>
    /// <returns>The session; dispose it to release its connection.</returns>
    /// <exception cref="InvalidOperationException">The factory requires a tenant to open.</exception>
    public IStatelessSession OpenStatelessSession() => OpenStateless(_opening.OpenWithoutTenant());

    /// <summary>Opens a stateless session bound to one tenant; see <see cref="OpenSession(TenantIdentifier)"/>.</summary>
    /// <param name="tenant">The immutable tenant scope.</param>
    /// <returns>The session.</returns>
    /// <exception cref="ArgumentException">The tenant identifier is invalid.</exception>
    /// <exception cref="InvalidOperationException">
    /// The factory has no isolation mechanism, or the tenant has no route, or its route does not
    /// share the dialect and binder instances of <see cref="Provider"/>.
    /// </exception>
    public IStatelessSession OpenStatelessSession(TenantIdentifier tenant) =>
        OpenStateless(_opening.OpenForTenant(tenant));

    /// <summary>Opens an explicit global-only stateless session; see <see cref="OpenSession(TenantScope)"/>.</summary>
    /// <param name="scope">The global scope.</param>
    /// <returns>The session.</returns>
    public IStatelessSession OpenStatelessSession(TenantScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);

        return OpenStateless(_opening.OpenGlobal());
    }

    internal ISession Open(
        DbConnection? connection,
        DbTransaction? transaction,
        TenantSelection tenant
    )
    {
        var admission = Admit(connection, transaction, tenant);

        return Open(admission.Opening, admission.Ownership);
    }

    internal IStatelessSession OpenStateless(
        DbConnection? connection,
        DbTransaction? transaction,
        TenantSelection tenant
    )
    {
        var admission = Admit(connection, transaction, tenant);

        return OpenStateless(admission.Opening, admission.Ownership);
    }

    /// <summary>
    /// Validates what a builder holds and chooses who owns the connection, in ADR-0018's order (both
    /// or neither, routing, tenant, driver type, open, same connection), for both kinds of session.
    /// </summary>
    private Admission Admit(
        DbConnection? connection,
        DbTransaction? transaction,
        TenantSelection tenant
    )
    {
        if (connection is null && transaction is null)
        {
            return new Admission(tenant.OpenWith(_opening), OwnedBySession.Instance);
        }

        if (connection is null || transaction is null)
        {
            throw new InvalidOperationException(
                "Supply both the connection and its transaction: a session never runs on a borrowed connection without the transaction it belongs to."
            );
        }

        _opening.EnsureAcceptsSuppliedConnection();

        var opening = tenant.OpenWith(_opening);

        SuppliedConnectionRules.EnsureUsable(opening.Provider, connection, transaction);

        return new Admission(opening, new SuppliedByApplication(connection, transaction));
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

    private StatelessSession OpenStateless(SessionOpening opening) =>
        OpenStateless(opening, OwnedBySession.Instance);

    private StatelessSession OpenStateless(SessionOpening opening, SessionOwnership ownership) =>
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

    private readonly record struct Admission(SessionOpening Opening, SessionOwnership Ownership);
}
