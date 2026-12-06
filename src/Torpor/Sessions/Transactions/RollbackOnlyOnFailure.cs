namespace Torpor.Sessions.Transactions;

/// <summary>
/// The reaction of a statement read in full or a command (<c>Get</c>, and the native queries and
/// commands): a failed driver call makes the user's transaction rollback-only, whatever the
/// exception, because the database may have aborted it already (ADR-0006, Decision 10). Outside the
/// user's transaction it does nothing: an implicit transaction is rolled back by its own owner, and
/// a statement in autocommit changed no tracked state.
/// </summary>
/// <remarks>
/// It reads the user's transaction from its source when the failure happens, the transaction the
/// failed statement was enlisted in, even if it began after the statement was prepared.
/// </remarks>
internal readonly struct RollbackOnlyOnFailure : IStatementFailureReaction
{
    private readonly IUserTransactionSource _transactions;

    /// <summary>Creates the reaction of a statement of the session behind <paramref name="transactions"/>.</summary>
    /// <param name="transactions">The source of the session's user transaction.</param>
    public RollbackOnlyOnFailure(IUserTransactionSource transactions) =>
        _transactions = transactions;

    public bool DriverCallFailed()
    {
        _transactions.Current?.MarkRollbackOnly();

        return false;
    }
}
