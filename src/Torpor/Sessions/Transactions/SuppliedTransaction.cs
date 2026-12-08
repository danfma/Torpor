using System;
using System.Threading.Tasks;

namespace Torpor.Sessions.Transactions;

/// <summary>
/// The transaction the application began, as the session's user transaction for its whole life
/// (ADR-0018, Decisions 3 to 5). Torpor cannot end it, so a failure inside it discards the session
/// (the application rolls back), beginning another is refused, and disposing it does nothing.
/// </summary>
internal sealed class SuppliedTransaction : IUserTransaction
{
    private readonly Action _discardSession;

    /// <summary>Creates the user transaction of a supplied session.</summary>
    /// <param name="discardSession">Makes the session refuse every later call except dispose.</param>
    public SuppliedTransaction(Action discardSession) => _discardSession = discardSession;

    public void FailedInside() => _discardSession();

    public void RefuseBegin() =>
        throw new InvalidOperationException(
            "The session runs in the application's transaction: Torpor never begins, commits or rolls back one there. Use the application's own transaction."
        );

    public void Dispose() { }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
