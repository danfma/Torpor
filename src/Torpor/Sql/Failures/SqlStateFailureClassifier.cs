using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Sql.Failures;

/// <summary>
/// The default <see cref="IFailureClassifier"/>: a failure is a server error when it, or an
/// exception it wraps, is a <see cref="DbException"/> whose <see cref="DbException.SqlState"/>
/// names a statement the server rejected, as a server-side cancellation does (Npgsql wraps SQLSTATE
/// 57014 in an <see cref="OperationCanceledException"/>). <see cref="DbException.SqlState"/> is
/// virtual, so the rule stays driver-independent; a driver that does not override it gets the
/// conservative answer.
/// </summary>
/// <remarks>
/// <para>
/// Some states say the outcome is unknown rather than rejected, so they are not server errors: an
/// empty or blank state, the SQL-standard class <c>08</c> (connection exception, which includes
/// <c>08007</c>, transaction resolution unknown) and <c>40003</c> (statement completion unknown).
/// A database that reports further such states gets its own classifier on the same rule, as
/// <see cref="PostgreSqlFailureClassifier"/> does; <see cref="FindSqlState"/> reads the state.
/// </para>
/// <para>
/// Only the <see cref="Exception.InnerException"/> chain is walked: an
/// <see cref="AggregateException"/> exposes its first inner exception there, so a server error
/// among its later ones is not seen and the session is discarded, which is the conservative side.
/// The walk stops after <see cref="MaxInnerExceptionDepth"/> steps, in case a pathological chain
/// has a cycle.
/// </para>
/// </remarks>
public sealed class SqlStateFailureClassifier : IFailureClassifier
{
    private const int MaxInnerExceptionDepth = 32;

    private const string ConnectionExceptionClass = "08";

    private const string StatementCompletionUnknown = "40003";

    private SqlStateFailureClassifier() { }

    /// <summary>Gets the shared, stateless instance.</summary>
    public static SqlStateFailureClassifier Instance { get; } = new();

    /// <inheritdoc />
    public bool IsServerError(Exception failure) => IsRejection(FindSqlState(failure));

    /// <summary>
    /// Finds the <see cref="DbException.SqlState"/> of the first <see cref="DbException"/> that has
    /// one, starting at <paramref name="failure"/> and following
    /// <see cref="Exception.InnerException"/> for at most 32 steps.
    /// </summary>
    /// <param name="failure">The exception the statement or batch threw.</param>
    /// <returns>
    /// The state as the driver reported it, or <see langword="null"/> if none was found.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="failure"/> is <see langword="null"/>.
    /// </exception>
    public static string? FindSqlState(Exception failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        var current = failure;
        var depth = 0;

        while (current is not DbException { SqlState: not null })
        {
            if (current.InnerException is not { } inner || ++depth == MaxInnerExceptionDepth)
            {
                return null;
            }

            current = inner;
        }

        return ((DbException)current).SqlState;
    }

    /// <summary>
    /// Tells whether a state found by <see cref="FindSqlState"/> rejects the statement, so it did
    /// not apply: not blank, not class <c>08</c> and not <c>40003</c>.
    /// </summary>
    internal static bool IsRejection([NotNullWhen(true)] string? sqlState) =>
        !string.IsNullOrWhiteSpace(sqlState)
        && !sqlState.StartsWith(ConnectionExceptionClass, StringComparison.Ordinal)
        && sqlState != StatementCompletionUnknown;
}
