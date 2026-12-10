namespace Torpor.Sessions.Transactions;

/// <summary>
/// What the native-statement I/O boundary does when a driver I/O call of a statement fails: the
/// execution (<c>ExecuteReader*</c>, <c>ExecuteNonQuery*</c>), a row read (<c>Read*</c>) or the
/// reader's close (ADR-0006, Decision 10). Each kind of statement picks its reaction: rollback-only
/// inside the user's transaction (<see cref="UserTransactionOnFailure"/>), or, for a stream in
/// autocommit that added entities, discarding the session (Decision 9).
/// </summary>
/// <remarks>
/// Implementations are small <see langword="readonly"/> structs used through a constrained type
/// parameter (<c>where TReaction : struct, IStatementFailureReaction</c>), so reacting allocates
/// nothing and dispatches no virtual call. They are copied, so whatever they read lives behind a
/// reference: the reaction is evaluated when the failure happens, against the live state, never
/// against a snapshot taken when the statement started.
/// </remarks>
internal interface IStatementFailureReaction
{
    /// <summary>
    /// Reacts to a failed driver call and declines the exception, so the call serves as an
    /// exception filter (<c>catch when (reaction.DriverCallFailed())</c>) that lets the exception
    /// propagate unchanged, without unwinding the stack. It also works where a rethrow is not
    /// allowed, such as inside a <c>finally</c> (CA2219).
    /// </summary>
    /// <returns>Always <see langword="false"/>.</returns>
    bool DriverCallFailed();

    /// <summary>
    /// Gets whether the reaction also applies to everything that follows the driver's invocation of
    /// the statement (reading the rows, closing the reader, taking the result, disposing the
    /// command), not only to the driver I/O calls. It is for a statement that may have written:
    /// whatever fails once the driver was called, the outcome is unknown. Everything before the
    /// invocation stays outside, because nothing was sent. A reaction that opts in is applied
    /// more than once for one failure (a failed call, then the filter around the rest), so it must be
    /// idempotent.
    /// </summary>
    static abstract bool CoversTheWholeStatement { get; }
}
