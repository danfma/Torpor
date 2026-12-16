using System;
using System.Diagnostics;
using Torpor.Sessions.Connections;
using Torpor.Sql.Failures;

namespace Torpor.Sessions.Writes;

/// <summary>
/// Settles a failed write that ran with no transaction around it: a single statement in autocommit,
/// or an atomic batch. Its outcome decides whether the session can be retried, and an applied
/// write whose generated version cannot be used (missing or failing conversion) always discards
/// the session. A local value of the session, so settling allocates nothing.
/// </summary>
internal readonly struct AutocommitOutcome
{
    private readonly SessionConnection _connection;
    private readonly IFailureClassifier _classifier;
    private readonly Action _discardSession;

    public AutocommitOutcome(
        SessionConnection connection,
        IFailureClassifier classifier,
        Action discardSession
    )
    {
        _connection = connection;
        _classifier = classifier;
        _discardSession = discardSession;
    }

    /// <summary>
    /// Settles the failure. A write never sent applied nothing. A sent write is known not to have
    /// applied only when the connection is still open and the provider's
    /// <see cref="IFailureClassifier"/> recognizes an error the server reported for it. Any other
    /// failure (a lost connection, a client-side timeout or cancellation, an I/O error) may hide a
    /// write that committed, so the outcome is unknown and the session is discarded, as after a
    /// failed commit: a retry must not insert the same rows twice. A classifier that throws cannot
    /// vouch for anything, so it discards the session too; the caller still rethrows the original
    /// failure.
    /// </summary>
    /// <param name="failure">The exception the write threw.</param>
    /// <param name="sent">
    /// Whether the failure happened after the write was handed to the driver.
    /// </param>
    public void Settle(Exception failure, bool sent)
    {
        Debug.Assert(
            !_connection.InTransaction,
            "An autocommit write is chosen only when no transaction is active."
        );

        if (!sent || (_connection.IsOpen && IsServerError(failure)))
        {
            return;
        }

        _discardSession();
    }

    /// <summary>
    /// Discards the session after a write with no transaction around it that applied but whose
    /// outcome the session cannot use (ADR-0016, Decision 4; ADR-0030, Decision 5): it returned no
    /// version or its returned version failed conversion. Returning the write to pending would let
    /// the next flush send it again.
    /// </summary>
    public void DiscardApplied() => _discardSession();

    /// <summary>
    /// Settles a failure while verifying the generated version of an autocommit write that already
    /// committed (ADR-0016, Decision 4; ADR-0030, Decision 5): always discards the session first
    /// (including on <see cref="StaleObjectStateException"/> or <see cref="OutOfMemoryException"/>),
    /// wraps a converter failure in an <see cref="InvalidOperationException"/> when a version was
    /// returned, and leaves a missing-version error or <see cref="OutOfMemoryException"/> unwrapped
    /// so the caller rethrows it cleanly.
    /// </summary>
    /// <param name="failure">The exception raised while verifying the returned version.</param>
    /// <param name="versionReturned">
    /// Whether a version value was read from the statement before verification failed.
    /// </param>
    public void FailAppliedVersion(Exception failure, bool versionReturned = true)
    {
        _discardSession();

        if (!versionReturned || failure is OutOfMemoryException or NoReturnedVersionException)
        {
            return;
        }

        throw new InvalidOperationException(
            "An autocommit write committed and returned a generated version, but its value converter failed. Because the write already committed, the session cannot retry or undo it and must be discarded.",
            failure
        );
    }

    private bool IsServerError(Exception failure)
    {
        try
        {
            return _classifier.IsServerError(failure);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Fail closed: a classifier that throws cannot vouch that the write did not apply, so
            // the outcome is unknown. Its exception must not replace the write's failure, which
            // the caller rethrows. Running out of memory is not the classifier's answer, so it
            // propagates.
            return false;
        }
    }
}
