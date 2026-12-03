using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;

namespace Torpor.Sql.Providers;

/// <summary>
/// Pairs the SQL text a database speaks with the driver that talks to it. It lives above
/// <c>Torpor.Sql</c>, which stays the base vocabulary that dialects and binders depend on. Every
/// part is validated, on construction and on <c>with</c> expressions alike.
/// </summary>
public sealed record DatabaseProvider
{
    private readonly ISqlDialect _dialect;
    private readonly IParameterBinder _binder;
    private readonly DbDataSource _dataSource;

    /// <summary>Initializes a new provider.</summary>
    /// <param name="dialect">Renders statements as text; pure and driver-independent.</param>
    /// <param name="binder">Adds typed parameters to commands; owned by the driver adapter.</param>
    /// <param name="dataSource">Opens connections to the database.</param>
    public DatabaseProvider(ISqlDialect dialect, IParameterBinder binder, DbDataSource dataSource)
    {
        _dialect = Required(dialect);
        _binder = Required(binder);
        _dataSource = Required(dataSource);
    }

    /// <summary>Gets the dialect that renders statements as text; pure and driver-independent.</summary>
    public ISqlDialect Dialect
    {
        get => _dialect;
        init => _dialect = Required(value);
    }

    /// <summary>Gets the binder that adds typed parameters to commands; owned by the driver adapter.</summary>
    public IParameterBinder Binder
    {
        get => _binder;
        init => _binder = Required(value);
    }

    /// <summary>Gets the data source that opens connections to the database.</summary>
    public DbDataSource DataSource
    {
        get => _dataSource;
        init => _dataSource = Required(value);
    }

    private static T Required<T>(
        T value,
        [CallerArgumentExpression(nameof(value))] string? name = null
    )
        where T : class
    {
        ArgumentNullException.ThrowIfNull(value, name);

        return value;
    }
}
