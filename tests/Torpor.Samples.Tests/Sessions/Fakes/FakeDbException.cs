using System.Data.Common;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// A driver exception. With a <see cref="SqlState"/>, it is an error the server reported; without
/// one, it is a client-side failure, such as an I/O error.
/// </summary>
internal sealed class FakeDbException(string message, string? sqlState) : DbException(message)
{
    public override string? SqlState => sqlState;
}
