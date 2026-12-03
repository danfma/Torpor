using System.Data.Common;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;

namespace Torpor.Sql;

/// <summary>Pairs the SQL text a database speaks with the driver that talks to it.</summary>
/// <param name="Dialect">Renders statements as text; pure and driver-independent.</param>
/// <param name="Binder">Adds typed parameters to commands; owned by the driver adapter.</param>
/// <param name="DataSource">Opens connections to the database.</param>
public sealed record DatabaseProvider(
    ISqlDialect Dialect,
    IParameterBinder Binder,
    DbDataSource DataSource
);
