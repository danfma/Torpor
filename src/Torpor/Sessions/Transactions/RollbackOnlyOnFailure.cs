namespace Torpor.Sessions.Transactions;

/// <summary>
/// The reaction of a statement read in full or a command (<c>Get</c>, and the native queries and
/// commands): a failed driver call makes the user's transaction rollback-only, whatever the
/// exception, because the database may have aborted it already (ADR-0006, Decision 10). Outside the
/// user's transaction it does nothing: an implicit transaction is rolled back by its own owner, and
/// a statement in autocommit changed no tracked state.
/// </summary>
internal readonly struct RollbackOnlyOnFailure : IStatementFailureReaction
{
    private readonly SessionTransaction? _transaction;

    /// <summary>Creates the reaction for a statement executed in the user's transaction, if any.</summary>
    /// <param name="transaction">
    /// The user's transaction the statement joins; <see langword="null"/> when there is none.
    /// </param>
    public RollbackOnlyOnFailure(SessionTransaction? transaction) => _transaction = transaction;

    public bool DriverCallFailed()
    {
        _transaction?.MarkRollbackOnly();

        return false;
    }
}
