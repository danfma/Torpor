namespace Torpor.Npgsql.Scenarios.Tenancy.Routing;

/// <summary>What separates the tenants of a routing scenario physically.</summary>
public enum RouteKind
{
    /// <summary>A database per tenant, each with a pool of its own.</summary>
    Database,

    /// <summary>A schema per tenant in one database, each with a schema-configured pool.</summary>
    Schema,
}
