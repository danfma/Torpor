using System;
using Microsoft.Extensions.Logging;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;

namespace Torpor.Diagnostics;

/// <summary>
/// What a factory's sessions report their statements through (ADR-0028): the statement logger, the
/// opt-ins, and what names the statements (placeholders, database system). Immutable and shared by
/// every session of the factory; the per-session state is a <see cref="SessionObservation"/>.
/// </summary>
internal sealed class StatementObserver
{
    private readonly ILogger? _logger;

    private StatementObserver(
        SessionDiagnostics diagnostics,
        PlaceholderStyle placeholders,
        string systemName
    )
    {
        Diagnostics = diagnostics;
        _logger = diagnostics.LoggerFactory?.CreateLogger(TorporDiagnostics.StatementLogCategory);
        Placeholders = placeholders;
        SystemName = systemName;
    }

    /// <summary>Gets the observer of a factory that logs nothing; listeners still see its statements.</summary>
    public static StatementObserver Off { get; } =
        new(SessionDiagnostics.None, PlaceholderStyle.Positional, "other_sql");

    /// <summary>Gets the options the factory was built with.</summary>
    public SessionDiagnostics Diagnostics { get; }

    /// <summary>Gets the statement logger, or <see langword="null"/> when the factory has none.</summary>
    public ILogger? Logger => _logger;

    /// <summary>Gets how the statements name their parameters, for the log.</summary>
    public PlaceholderStyle Placeholders { get; }

    /// <summary>
    /// Gets the <c>db.system.name</c> of the provider's database: <c>postgresql</c> for the core's
    /// PostgreSQL dialect, <c>other_sql</c> otherwise.
    /// </summary>
    public string SystemName { get; }

    /// <summary>Gets whether executed (and cancelled) statements are logged now.</summary>
    public bool LogsStatements => IsEnabled(LogLevel.Debug);

    /// <summary>Gets whether failed statements are logged now.</summary>
    public bool LogsFailures => IsEnabled(LogLevel.Error);

    /// <summary>
    /// Gets whether a statement that begins now is observed: logged, or traced for a listener. The
    /// whole cost of a statement when nothing observes it (ADR-0028, Decision 7).
    /// </summary>
    public bool ObservesStatements => LogsStatements || TorporTelemetry.Source.HasListeners();

    /// <summary>
    /// Asks the logger whether a level is enabled. A logger that throws (Microsoft's aggregate
    /// logger rethrows its providers' failures) answers no: an observer never changes an outcome
    /// (ADR-0028, Decision 4).
    /// </summary>
    /// <param name="level">The level.</param>
    /// <returns>Whether the factory has a logger and it is enabled for <paramref name="level"/>.</returns>
    public bool IsEnabled(LogLevel level)
    {
        if (_logger is null)
        {
            return false;
        }

        try
        {
            return _logger.IsEnabled(level);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Creates the observer of a factory.</summary>
    /// <param name="diagnostics">The factory's options.</param>
    /// <param name="provider">The provider the factory's SQL was compiled for.</param>
    /// <returns>The observer.</returns>
    public static StatementObserver For(SessionDiagnostics diagnostics, DatabaseProvider provider)
    {
        // The conventions' value for a SQL database they do not name (ADR-0028, Decision 5).
        var systemName = provider.Dialect is PostgreSqlDialect ? "postgresql" : "other_sql";

        return new StatementObserver(diagnostics, provider.Binder.Placeholders, systemName);
    }
}
