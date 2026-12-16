using Torpor.Sql.Binding;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>Binds a query's mandatory tenant ownership parameter when an entity is tenant-scoped.</summary>
internal interface ITenantBinder
{
    void BindTenant(ParameterSink sink);
}
