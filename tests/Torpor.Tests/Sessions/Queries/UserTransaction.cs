using Torpor.Sessions.Transactions;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>A user-transaction source whose transaction a test sets, as a session's changes.</summary>
internal sealed class UserTransaction : IUserTransactionSource
{
    public SessionTransaction? Current { get; set; }
}
