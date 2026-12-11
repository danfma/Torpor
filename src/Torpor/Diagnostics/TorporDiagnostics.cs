namespace Torpor.Diagnostics;

/// <summary>
/// The names applications subscribe to (ADR-0028): the activity source and the meter, the
/// statement log's category and its event ids, and the instruments.
/// </summary>
public static class TorporDiagnostics
{
    /// <summary>The name of the activity source of statements and flushes.</summary>
    public const string ActivitySourceName = "Torpor";

    /// <summary>The name of the meter of the flush and stale-object instruments.</summary>
    public const string MeterName = "Torpor";

    /// <summary>The category of the statement log.</summary>
    public const string StatementLogCategory = "Torpor.Statements";

    /// <summary>The id of the event of a statement that executed, at <c>Debug</c>.</summary>
    public const int StatementExecutedEventId = 1001;

    /// <summary>The id of the event of a statement that failed, at <c>Error</c>.</summary>
    public const int StatementFailedEventId = 1002;

    /// <summary>The id of the event of one statement of a batch that executed, at <c>Debug</c>.</summary>
    public const int BatchStatementExecutedEventId = 1003;

    /// <summary>The id of the event of a batch that failed, at <c>Error</c>.</summary>
    public const int BatchFailedEventId = 1004;

    /// <summary>
    /// The id of the event of a statement whose execution was cancelled (an
    /// <see cref="System.OperationCanceledException"/>), at <c>Debug</c>.
    /// </summary>
    public const int StatementCanceledEventId = 1005;

    /// <summary>
    /// The id of the event of a batch whose execution was cancelled (an
    /// <see cref="System.OperationCanceledException"/>), at <c>Debug</c>.
    /// </summary>
    public const int BatchCanceledEventId = 1006;

    /// <summary>The operation name of a statement's activity.</summary>
    public const string StatementActivityName = "torpor.statement";

    /// <summary>The operation and display name of a flush's activity.</summary>
    public const string FlushActivityName = "torpor.flush";

    /// <summary>The histogram of the statements each flush sent.</summary>
    public const string FlushStatementsInstrument = "torpor.flush.statements";

    /// <summary>The histogram of the entities a session tracked when a flush ended.</summary>
    public const string FlushTrackedEntitiesInstrument = "torpor.flush.tracked_entities";

    /// <summary>The counter of the stale-object failures Torpor raised.</summary>
    public const string StaleObjectFailuresInstrument = "torpor.stale_object.failures";
}
