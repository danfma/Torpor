using System;
using System.Data.Common;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Sessions;

/// <summary>
/// Opens sessions with options, as NHibernate's <c>ISessionBuilder</c> does (ADR-0018). Its
/// members return the same builder, a later call replaces an earlier one, and a builder may open
/// any number of sessions. Not thread-safe.
/// </summary>
/// <remarks>
/// <para>
/// With a connection and a transaction the application began, the session reads and writes inside
/// that transaction and never opens, closes, commits, rolls back or disposes either. The session
/// lives at most as long as the transaction: dispose it before the application commits. Torpor does
/// not flush at dispose; call <see cref="ISession.Flush"/> before committing, in every flush mode.
/// </para>
/// <para>
/// After a failed flush or a failed driver call the session must be discarded and the application
/// must roll back. Depending on the failure, PostgreSQL has aborted the transaction (a later
/// <c>Commit()</c> through Npgsql reports success while committing nothing), or the transaction is
/// intact with part of a flush already applied (a commit would keep that partial state). Torpor
/// cannot tell which, and cannot prevent either. A usage error leaves the session usable; for a
/// read only, so does a client-side failure before the driver call (preparing, binding, a
/// converter) or a hydration failure. Any failure in a flush's write phase, and any failed driver
/// call of a read, discards it.
/// </para>
/// <para>
/// Torpor does not detect two sessions on one connection (NHibernate documents the same warning):
/// a connection serves one session at a time.
/// </para>
/// </remarks>
public sealed class SessionBuilder
{
    private readonly SessionFactory _factory;

    private DbConnection? _connection;
    private DbTransaction? _transaction;
    private TenantSelection _tenant = TenantSelection.None;

    internal SessionBuilder(SessionFactory factory) => _factory = factory;

    /// <summary>Opens the session over a connection the application owns.</summary>
    /// <param name="connection">An open connection of the factory's provider.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection"/> is <see langword="null"/>.</exception>
    public SessionBuilder Connection(DbConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _connection = connection;

        return this;
    }

    /// <summary>
    /// Opens the session inside a transaction the application began on the supplied connection:
    /// Torpor's deviation from NHibernate, which cannot receive one.
    /// </summary>
    /// <param name="transaction">The application's active transaction.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="transaction"/> is <see langword="null"/>.</exception>
    public SessionBuilder Transaction(DbTransaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        _transaction = transaction;

        return this;
    }

    /// <summary>Opens the session bound to one tenant, as <see cref="SessionFactory.OpenSession(TenantIdentifier)"/>.</summary>
    /// <param name="tenant">The tenant.</param>
    /// <returns>This builder.</returns>
    public SessionBuilder Tenant(TenantIdentifier tenant)
    {
        _tenant = TenantSelection.Of(tenant);

        return this;
    }

    /// <summary>Opens an explicit global-only session, as <see cref="SessionFactory.OpenSession(TenantScope)"/>.</summary>
    /// <param name="scope">The global scope.</param>
    /// <returns>This builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scope"/> is <see langword="null"/>.</exception>
    public SessionBuilder Tenant(TenantScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        _tenant = TenantSelection.Global();

        return this;
    }

    /// <summary>Opens a session with what the builder holds. Sends nothing to the database.</summary>
    /// <returns>The session.</returns>
    /// <exception cref="InvalidOperationException">
    /// Only one of the connection and the transaction was supplied; the factory routes tenants to
    /// databases; the connection is not of the factory's provider, is not open, or the transaction
    /// does not belong to it (or already completed); or the tenant rules of
    /// <see cref="SessionFactory.OpenSession()"/> fail.
    /// </exception>
    /// <exception cref="ArgumentException">The tenant identifier is invalid.</exception>
    /// <exception cref="ObjectDisposedException">
    /// The provider's data source was disposed: checking the connection's type creates one unopened
    /// connection of the provider.
    /// </exception>
    public ISession OpenSession() => _factory.Open(_connection, _transaction, _tenant);

    /// <summary>
    /// Opens a stateless session (ADR-0033) with what the builder holds, under the same validation
    /// and ownership rules as <see cref="OpenSession"/>: Torpor never opens, commits, rolls back,
    /// closes or disposes a connection or transaction the application supplied. Sends nothing to the
    /// database.
    /// </summary>
    /// <returns>The session.</returns>
    /// <exception cref="InvalidOperationException">
    /// Only one of the connection and the transaction was supplied; the factory routes tenants to
    /// databases; the connection is not of the factory's provider, is not open, or the transaction
    /// does not belong to it (or already completed); or the tenant rules of
    /// <see cref="SessionFactory.OpenSession()"/> fail.
    /// </exception>
    /// <exception cref="ArgumentException">The tenant identifier is invalid.</exception>
    /// <exception cref="ObjectDisposedException">
    /// The provider's data source was disposed: checking the connection's type creates one unopened
    /// connection of the provider.
    /// </exception>
    public IStatelessSession OpenStatelessSession() =>
        _factory.OpenStateless(_connection, _transaction, _tenant);
}
