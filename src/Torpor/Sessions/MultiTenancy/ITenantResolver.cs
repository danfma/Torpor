namespace Torpor.Sessions.MultiTenancy;

/// <summary>Resolves the authorized tenant for the current unit-of-work scope.</summary>
/// <remarks>
/// Synchronous and I/O-free. Hosting calls this once when the scope first resolves its session;
/// the factory does not retain the resolver. Return a valid tenant or throw when none is authorized.
/// </remarks>
public interface ITenantResolver
{
    /// <summary>Gets the tenant to bind immutably when opening a session.</summary>
    TenantIdentifier ResolveTenant();
}
