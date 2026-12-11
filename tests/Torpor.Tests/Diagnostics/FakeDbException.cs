using System.Data.Common;

namespace Torpor.Tests.Diagnostics;

/// <summary>A driver exception carrying a SQLSTATE, as Npgsql's <c>PostgresException</c> does.</summary>
internal sealed class FakeDbException(string message, string sqlState) : DbException(message)
{
    public override string SqlState => sqlState;
}
