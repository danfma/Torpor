using System;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>The statements the pessimistic lock tests expect (ADR-0020), and how they open a supplied session.</summary>
internal static class LockStatements
{
    public const string SelectOrder =
        "SELECT \"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\" FROM \"orders\" WHERE \"id\" = $1";

    public const string VerifyOrder =
        "SELECT \"id\" FROM \"orders\" WHERE \"id\" = $1 AND \"version\" = $2";

    public const string VerifyPage = "SELECT \"slug\" FROM \"pages\" WHERE \"slug\" = $1";

    public const string NoTransaction =
        "A pessimistic lock lasts until its transaction ends: begin a transaction (session.BeginTransaction) before locking.";

    public const string NotTracked =
        "Lock reattaches nothing: the entity is not tracked by this session";

    /// <summary>The clause PostgreSQL writes for a mode.</summary>
    public static string ClauseOf(LockMode lockMode) =>
        lockMode switch
        {
            LockMode.Upgrade => " FOR UPDATE",
            LockMode.UpgradeNoWait => " FOR UPDATE NOWAIT",
            LockMode.UpgradeNoKey => " FOR NO KEY UPDATE",
            _ => throw new ArgumentOutOfRangeException(nameof(lockMode), lockMode, null),
        };

    /// <summary>A session over a connection and a transaction the application supplied (ADR-0018).</summary>
    public static (ISession Session, FakeTransaction Transaction) OpenSupplied(
        SessionScenario scenario
    )
    {
        var (connection, transaction) = SuppliedSessionOpeningTests.Application(scenario.Database);

        var session = scenario
            .Factory.WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .OpenSession();

        return (session, transaction);
    }
}
