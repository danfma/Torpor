namespace Torpor.Sessions.Transactions;

/// <summary>
/// The reaction of a statement that may have written (<c>LockMode.Force</c>, ADR-0020 Amendment 4):
/// like <see cref="UserTransactionOnFailure"/>, a failure tells the user's transaction, but it also
/// covers everything that follows the driver's invocation (reading the result, closing the reader,
/// disposing the command), because once the statement was sent whatever fails leaves its outcome
/// unknown. A failure before the invocation (preparing, opening, a cancelled token) sent nothing and
/// is not covered.
/// </summary>
/// <remarks>It is applied more than once for one failure, which is harmless: telling a transaction twice is the same as telling it once.</remarks>
internal readonly struct UserTransactionOnWriteFailure : IStatementFailureReaction
{
    private readonly IUserTransactionSource _transactions;

    /// <summary>Creates the reaction of a statement of the session behind <paramref name="transactions"/>.</summary>
    /// <param name="transactions">The source of the session's user transaction.</param>
    public UserTransactionOnWriteFailure(IUserTransactionSource transactions) =>
        _transactions = transactions;

    public static bool CoversTheWholeStatement => true;

    public bool DriverCallFailed()
    {
        _transactions.Current?.FailedInside();

        return false;
    }
}
