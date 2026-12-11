using System;
using Microsoft.Extensions.Logging;

namespace Torpor.Diagnostics;

/// <summary>
/// The source-generated events of the statement log (ADR-0028, Decision 4), category
/// <see cref="TorporDiagnostics.StatementLogCategory"/>. AOT-safe: the generator writes the
/// formatting, no reflection is involved.
/// </summary>
internal static partial class StatementLog
{
    [LoggerMessage(
        EventId = TorporDiagnostics.StatementExecutedEventId,
        EventName = "StatementExecuted",
        Level = LogLevel.Debug,
        Message = "Executed statement in {ElapsedMilliseconds:0.###} ms, {Rows} rows (session {SessionId}, transaction {TransactionId}) [{Parameters}]\n{Statement}"
    )]
    public static partial void StatementExecuted(
        ILogger logger,
        double elapsedMilliseconds,
        int rows,
        long sessionId,
        long transactionId,
        string parameters,
        string statement
    );

    [LoggerMessage(
        EventId = TorporDiagnostics.StatementFailedEventId,
        EventName = "StatementFailed",
        Level = LogLevel.Error,
        Message = "Failed statement (session {SessionId}, transaction {TransactionId}) [{Parameters}]\n{Statement}"
    )]
    public static partial void StatementFailed(
        ILogger logger,
        Exception exception,
        long sessionId,
        long transactionId,
        string parameters,
        string statement
    );

    [LoggerMessage(
        EventId = TorporDiagnostics.BatchStatementExecutedEventId,
        EventName = "BatchStatementExecuted",
        Level = LogLevel.Debug,
        Message = "Executed batch statement {Position} of {BatchSize} in {ElapsedMilliseconds:0.###} ms (the whole batch), {Rows} rows (session {SessionId}, transaction {TransactionId}) [{Parameters}]\n{Statement}"
    )]
    public static partial void BatchStatementExecuted(
        ILogger logger,
        int position,
        int batchSize,
        double elapsedMilliseconds,
        int rows,
        long sessionId,
        long transactionId,
        string parameters,
        string statement
    );

    [LoggerMessage(
        EventId = TorporDiagnostics.StatementCanceledEventId,
        EventName = "StatementCanceled",
        Level = LogLevel.Debug,
        Message = "Canceled statement (session {SessionId}, transaction {TransactionId}) [{Parameters}]\n{Statement}"
    )]
    public static partial void StatementCanceled(
        ILogger logger,
        Exception exception,
        long sessionId,
        long transactionId,
        string parameters,
        string statement
    );

    [LoggerMessage(
        EventId = TorporDiagnostics.BatchCanceledEventId,
        EventName = "BatchCanceled",
        Level = LogLevel.Debug,
        Message = "Canceled batch of {BatchSize} statements (session {SessionId}, transaction {TransactionId})\n{Statements}"
    )]
    public static partial void BatchCanceled(
        ILogger logger,
        Exception exception,
        int batchSize,
        long sessionId,
        long transactionId,
        string statements
    );

    [LoggerMessage(
        EventId = TorporDiagnostics.BatchFailedEventId,
        EventName = "BatchFailed",
        Level = LogLevel.Error,
        Message = "Failed batch of {BatchSize} statements (session {SessionId}, transaction {TransactionId})\n{Statements}"
    )]
    public static partial void BatchFailed(
        ILogger logger,
        Exception exception,
        int batchSize,
        long sessionId,
        long transactionId,
        string statements
    );
}
