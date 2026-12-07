namespace Torpor.Hosting;

/// <summary>
/// Resolves the tenant associated with the current dependency-injection scope. Reserved for the
/// multi-tenancy phase; current session creation does not invoke it.
/// </summary>
public interface ITorporTenantResolver { }
