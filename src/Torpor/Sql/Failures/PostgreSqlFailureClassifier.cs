using System;

namespace Torpor.Sql.Failures;

/// <summary>
/// The <see cref="IFailureClassifier"/> for PostgreSQL: the SQLSTATE rule of
/// <see cref="SqlStateFailureClassifier"/>, plus the server states that end the backend session,
/// which leave the outcome of a write unknown: <c>57P01</c> (admin shutdown), <c>57P02</c> (crash
/// shutdown) and <c>57P03</c> (cannot connect now). <c>57014</c> (query canceled) stays a server
/// rejection: the server cancelled the statement and applied nothing.
/// </summary>
/// <remarks>
/// It is database knowledge, not driver knowledge, so it lives in the core beside
/// <see cref="Dialects.PostgreSqlDialect"/>, and any PostgreSQL driver adapter can use it.
/// </remarks>
public sealed class PostgreSqlFailureClassifier : IFailureClassifier
{
    private const string AdminShutdown = "57P01";

    private const string CrashShutdown = "57P02";

    private const string CannotConnectNow = "57P03";

    private PostgreSqlFailureClassifier() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static PostgreSqlFailureClassifier Instance { get; } = new();

    /// <inheritdoc />
    public bool IsServerError(Exception failure)
    {
        var sqlState = SqlStateFailureClassifier.FindSqlState(failure);

        return SqlStateFailureClassifier.IsRejection(sqlState) && !EndsTheBackend(sqlState);
    }

    private static bool EndsTheBackend(string sqlState) =>
        sqlState is AdminShutdown or CrashShutdown or CannotConnectNow;
}
