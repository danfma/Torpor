namespace Torpor.Sessions.MultiTenancy;

/// <summary>How a <see cref="TenantIsolation"/> separates tenants; read-only vocabulary.</summary>
/// <remarks>
/// NHibernate's <c>MultiTenancyStrategy</c> has None and Database; Column is Torpor's name for the
/// shared-table model. A schema per tenant is a Database route whose data source selects the schema.
/// </remarks>
public enum MultiTenancyStrategy
{
    /// <summary>No explicit strategy; TenantId mappings still isolate by column.</summary>
    None,

    /// <summary>Shared tables: a tenant is required, and TenantId mappings isolate by column.</summary>
    Column,

    /// <summary>
    /// A database (or schema) per tenant: each tenant session runs on the provider its route
    /// resolves to, with column isolation in addition wherever TenantId is mapped.
    /// </summary>
    Database,
}
