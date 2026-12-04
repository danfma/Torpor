using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Sql.Failures;

namespace Torpor.Npgsql.IntegrationTests;

/// <summary>
/// What <see cref="NpgsqlProvider.Create"/> wires, and how Npgsql's exceptions meet it.
/// </summary>
public sealed class NpgsqlProviderTests
{
    [Test]
    public async Task ItClassifiesFailuresAsPostgreSql()
    {
        await using var dataSource = NpgsqlDataSource.Create("Host=localhost");

        await Assert
            .That(NpgsqlProvider.Create(dataSource).FailureClassifier)
            .IsSameReferenceAs(PostgreSqlFailureClassifier.Instance);
    }

    [Test]
    public async Task APostgresExceptionCarriesTheStateTheClassifierReads()
    {
        var shutdown = new PostgresException("terminating connection", "FATAL", "FATAL", "57P01");

        var cancelled = new OperationCanceledException(
            "cancelled",
            new PostgresException("canceling statement", "ERROR", "ERROR", "57014")
        );

        await Assert.That(PostgreSqlFailureClassifier.Instance.IsServerError(shutdown)).IsFalse();
        await Assert.That(PostgreSqlFailureClassifier.Instance.IsServerError(cancelled)).IsTrue();
    }
}
