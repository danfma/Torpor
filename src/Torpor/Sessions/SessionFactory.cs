using System;
using Torpor.Sql.Providers;

namespace Torpor.Sessions;

/// <summary>
/// Opens sessions over one database provider and one frozen set of mappings. Build it once at
/// startup and share it: it is immutable after <see cref="Create"/> and thread-safe.
/// </summary>
public sealed class SessionFactory
{
    private readonly CompiledCatalog _catalog;

    private SessionFactory(DatabaseProvider provider, CompiledCatalog catalog)
    {
        Provider = provider;
        _catalog = catalog;
    }

    /// <summary>Gets the provider the factory's sessions talk to.</summary>
    public DatabaseProvider Provider { get; }

    /// <summary>Opens a session. The session opens its connection on first use.</summary>
    /// <returns>The session; dispose it to release its connection.</returns>
    public ISession OpenSession() => new Session(Provider, _catalog);

    /// <summary>
    /// Builds a factory: registers the mappings, freezes them, verifies each against its entity and
    /// renders its SQL with the provider's dialect.
    /// </summary>
    /// <param name="provider">The database provider.</param>
    /// <param name="register">
    /// Registers the mappings, usually the generated <c>TorporMappings.AddTo</c>. The catalog it
    /// receives is copied afterwards, so registering into it later has no effect on this factory.
    /// </param>
    /// <returns>The factory.</returns>
    /// <exception cref="InvalidOperationException">An entity is registered more than once.</exception>
    /// <exception cref="AggregateException">One or more mappings do not match their entity.</exception>
    public static SessionFactory Create(DatabaseProvider provider, Action<MappingCatalog> register)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(register);

        var registrations = new MappingCatalog();

        register(registrations);

        return new SessionFactory(
            provider,
            CompiledCatalog.Compile(registrations.Models, provider)
        );
    }
}
