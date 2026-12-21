using System;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>Binds a fixed tenant identifier parameter under <c>TenantIsolation.Column</c>.</summary>
internal sealed class ColumnTenantBinder(Guid tenant) : ITenantBinder
{
    public void BindTenant(ParameterSink sink) => sink.Add(tenant);
}
