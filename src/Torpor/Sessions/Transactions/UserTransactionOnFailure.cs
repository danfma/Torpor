namespace Torpor.Sessions.Transactions;

/// <summary>
/// The reaction of a statement read in full or a command (<c>Get</c>, and the native queries and
/// commands): a failed driver call tells the user's transaction it failed inside, whatever the
/// exception, because the database may have aborted it already (ADR-0006, Decision 10). A
/// session's own transaction becomes rollback-only; a transaction the application supplied
/// discards the session (ADR-0018, Decision 5). Outside the user's transaction it does nothing: an
/// implicit transaction is rolled back by its own owner, and a statement in autocommit changed no
/// tracked state.
/// </summary>
/// <remarks>
/// It reads the user's transaction from its source when the failure happens, the transaction the
/// failed statement was enlisted in, even if it began after the statement was prepared.
/// </remarks>
internal readonly struct UserTransactionOnFailure : IStatementFailureReaction
{
    private readonly IUserTransactionSource _transactions;

    /// <summary>Creates the reaction of a statement of the session behind <paramref name="transactions"/>.</summary>
    /// <param name="transactions">The source of the session's user transaction.</param>
    public UserTransactionOnFailure(IUserTransactionSource transactions) =>
        _transactions = transactions;

    public static bool CoversTheWholeStatement => false;

    public bool DriverCallFailed()
    {
        _transactions.Current?.FailedInside();

        return false;
    }
}
