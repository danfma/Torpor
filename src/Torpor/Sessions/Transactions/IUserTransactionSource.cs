namespace Torpor.Sessions.Transactions;

/// <summary>
/// The user's transaction (a <see cref="SessionTransaction"/>, or the application's supplied one)
/// as it stands at the moment of asking, read by a statement's failure reaction when the failure
/// happens, not when the statement was prepared: a native query is built before it executes, and a
/// transaction begun in between is the one its commands join (ADR-0006, Decisions 3 and 10).
/// </summary>
internal interface IUserTransactionSource
{
    /// <summary>Gets the user's active transaction; <see langword="null"/> when there is none.</summary>
    IUserTransaction? Current { get; }
}
