using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Torpor.Sql.Binding;
using Torpor.Sql.Failures;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Providers;

/// <summary>
/// Pairs the SQL text a database speaks with the driver that talks to it. It lives above
/// <c>Torpor.Sql</c>, which stays the base vocabulary that dialects and binders depend on. Every
/// part is validated, on construction and on <c>with</c> expressions alike. The parts the
/// constructor does not take are optional, with defaults that suit any ADO.NET driver.
/// </summary>
/// <remarks>
/// <para>
/// A driver must report the rows a statement affected (<c>ExecuteNonQuery</c>, and
/// <c>DbBatchCommand.RecordsAffected</c> in a batch) for the update and delete of a versioned or
/// tenant-scoped entity type (ADR-0010/0013). A driver that
/// reports -1 breaks the contract and the write throws <see cref="InvalidOperationException"/>
/// rather than skip the check. Only unversioned global entities ignore the count.
/// </para>
/// <para>
/// A driver must also refuse to enlist a command in a transaction that already completed, as
/// Npgsql does (<c>InvalidOperationException</c>, before anything is sent): a session over a
/// connection and a transaction the application supplied relies on it, so that a statement
/// issued after the application ended its transaction fails instead of running in autocommit
/// (ADR-0018, Decision 5).
/// </para>
/// </remarks>
public sealed record DatabaseProvider
{
    private readonly ISqlDialect _dialect;
    private readonly IParameterBinder _binder;
    private readonly DbDataSource _dataSource;
    private readonly WriteBatching _writeBatching = WriteBatching.InTransaction;
    private readonly IFailureClassifier _failureClassifier = SqlStateFailureClassifier.Instance;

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

    /// <summary>
    /// Gets how a flush with two or more writes reaches the database. Defaults to
    /// <see cref="WriteBatching.InTransaction"/>, which is safe for any driver that can batch; a
    /// driver adapter that verified its batches are all-or-nothing sets
    /// <see cref="WriteBatching.Atomic"/>. Without batch support on the connection, every value
    /// behaves as <see cref="WriteBatching.None"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The value is not a defined <see cref="Providers.WriteBatching"/>.
    /// </exception>
    public WriteBatching WriteBatching
    {
        get => _writeBatching;
        init => _writeBatching = Defined(value);
    }

    /// <summary>
    /// Gets what tells a write the server rejected from one with an unknown outcome. Defaults to a
    /// classifier that reads <see cref="DbException.SqlState"/> through the inner-exception chain.
    /// </summary>
    public IFailureClassifier FailureClassifier
    {
        get => _failureClassifier;
        init => _failureClassifier = Required(value);
    }

    /// <summary>
    /// Gets what reads the database's catalog for <c>SessionFactory.ValidateSchemaAsync</c>
    /// (ADR-0029), or <see langword="null"/>, the default, when the provider cannot validate its
    /// schema. <c>NpgsqlProvider.Create</c> sets <see cref="PostgreSqlSchemaReader"/>.
    /// </summary>
    public ISchemaReader? SchemaReader { get; init; }

    /// <summary>
    /// Tells whether this provider can execute the SQL compiled for <paramref name="template"/>:
    /// the same dialect and binder instances (the placeholder style belongs to the binder), not
    /// merely equal types. The one definition of route compatibility (ADR-0013, Decision 2).
    /// </summary>
    internal bool ExecutesSqlCompiledFor(DatabaseProvider template) =>
        ReferenceEquals(Dialect, template.Dialect) && ReferenceEquals(Binder, template.Binder);

    /// <summary>
    /// Tells whether <paramref name="connection"/> is of the type this provider's data source
    /// creates (ADR-0018, Decision 2): the binder and the dialect were compiled for that driver,
    /// and the batch capability probe was answered by a connection of that type. A connection
    /// is created and disposed, never opened, to read the type.
    /// </summary>
    internal bool IsConnectionOf(DbConnection connection)
    {
        using var probe = DataSource.CreateConnection();

        return probe.GetType() == connection.GetType();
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

    private static WriteBatching Defined(
        WriteBatching value,
        [CallerArgumentExpression(nameof(value))] string? name = null
    ) =>
        Enum.IsDefined(value)
            ? value
            : throw new ArgumentOutOfRangeException(name, value, "Unknown write batching.");
}
