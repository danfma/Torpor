using Torpor.Conversion;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>What a projected criteria needs of the session that made it, of either kind.</summary>
/// <param name="Origin">The session that runs the statements.</param>
/// <param name="Dialect">The factory's dialect.</param>
/// <param name="Binder">The factory's parameter binder.</param>
/// <param name="Tenant">What binds the session's tenant.</param>
/// <param name="Conversions">The value conversions of the factory, which a result is read with.</param>
internal readonly record struct ProjectingSession(
    IQueryOrigin Origin,
    ISqlDialect Dialect,
    IParameterBinder Binder,
    ITenantBinder Tenant,
    ValueConversions Conversions
);
