using Torpor.Sql.Binding;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>No-op tenant binder for global entities and <c>TenantIsolation.Database</c>.</summary>
internal sealed class NoTenantBinder : ITenantBinder
{
    public static NoTenantBinder Instance { get; } = new();

    private NoTenantBinder() { }

    public void BindTenant(ParameterSink sink) { }
}
