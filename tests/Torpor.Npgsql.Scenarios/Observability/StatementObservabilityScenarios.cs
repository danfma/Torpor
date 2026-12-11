using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Diagnostics;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Observability;

/// <summary>
/// Statement observability against a real PostgreSQL through the Npgsql adapter (ADR-0028): the
/// statement log with the real binder's parameters masked and shown, the activities' tags, and a
/// failure the server reports. Also run as a Native AOT binary, which proves the source-generated
/// log definitions and the listeners need no reflection.
/// </summary>
public abstract class StatementObservabilityScenarios
{
    private const string InsertOrder =
        "INSERT INTO \"orders\" (\"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\") "
        + "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)";

    private const string MaskedInsert = "$1=?, $2=?, $3=?, $4=?, $5=?, $6=?, $7=?, $8=?, $9=?";

    private readonly ScenarioDatabase _database;

    protected StatementObservabilityScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AWriteIsLoggedWithItsTextRowsAndMaskedParameters(SessionApi api)
    {
        var log = new StatementLogCapture();

        await using var scenario = NpgsqlScenario.Open(
            _database,
            diagnostics: new SessionDiagnostics { LoggerFactory = log }
        );
        await using var session = scenario.Factory.OpenSession();

        session.Add(NewOrder(Guid.NewGuid()));
        await session.Flush(api);

        var entry = log.Entries.Single();

        await Assert.That(entry.Level).IsEqualTo(LogLevel.Debug);
        await Assert.That(entry.EventId).IsEqualTo(TorporDiagnostics.StatementExecutedEventId);
        await Assert.That(entry.Fields["Statement"]).IsEqualTo(InsertOrder);
        await Assert.That(entry.Fields["Parameters"]).IsEqualTo(MaskedInsert);
        await Assert.That(entry.Fields["Rows"]).IsEqualTo(1);
        await Assert.That(entry.Fields["TransactionId"]).IsEqualTo(0L);
    }

    [Test]
    public async Task TheRealBindersValuesAreLoggedWhenTheApplicationOptsIn()
    {
        var log = new StatementLogCapture();
        var id = Guid.NewGuid();

        await using var scenario = NpgsqlScenario.Open(
            _database,
            diagnostics: new SessionDiagnostics { LoggerFactory = log, LogParameterValues = true }
        );
        await using var session = scenario.Factory.OpenSession();

        session.Add(NewOrder(id));
        await session.FlushAsync();

        var parameters = (string)log.Entries.Single().Fields["Parameters"]!;

        await Assert.That(parameters).StartsWith($"$1='{id}', $2='2026-0042', ");
        await Assert.That(parameters).Contains("$7=99.9, $8='BRL'");
    }

    [Test]
    public async Task AReadAndABatchAreClientActivitiesWithThePostgreSqlTags()
    {
        using var activities = new ScenarioActivities();

        await using var scenario = NpgsqlScenario.Open(
            _database,
            diagnostics: new SessionDiagnostics { TraceStatementText = true }
        );

        var id = Guid.NewGuid();

        await using (var session = scenario.Factory.OpenSession())
        {
            session.Add(NewOrder(id));
            session.Add(NewOrder(Guid.NewGuid()));
            await session.FlushAsync();
        }

        await using (var session = scenario.Factory.OpenSession())
        {
            _ = await session.GetAsync<Order, OrderId>(OrderId.From(id));
        }

        var database = new NpgsqlConnectionStringBuilder(_database.ConnectionString).Database;
        var batch = activities.Statements[0];
        var read = activities.Statements[1];

        await Assert.That(batch.DisplayName).IsEqualTo("BATCH INSERT");
        await Assert.That(batch.GetTagItem("db.operation.batch.size")).IsEqualTo(2);
        await Assert
            .That(batch.GetTagItem("db.query.text"))
            .IsEqualTo($"{InsertOrder}; {InsertOrder}");
        await Assert.That(batch.GetTagItem("torpor.rows_affected")).IsEqualTo(2);
        await Assert.That(batch.ParentSpanId).IsEqualTo(activities.Flushes.Single().SpanId);
        await Assert.That(read.DisplayName).IsEqualTo("SELECT");
        await Assert.That(read.GetTagItem("db.system.name")).IsEqualTo("postgresql");
        await Assert.That(read.GetTagItem("db.namespace")).IsEqualTo(database);
        await Assert.That(read.GetTagItem("db.response.returned_rows")).IsEqualTo(1);
    }

    [Test]
    public async Task AStatementTheServerRejectsIsLoggedAsFailedWithTheServersException()
    {
        var log = new StatementLogCapture();
        var id = Guid.NewGuid();

        await using var scenario = NpgsqlScenario.Open(
            _database,
            diagnostics: new SessionDiagnostics { LoggerFactory = log }
        );

        await using (var session = scenario.Factory.OpenSession())
        {
            session.Add(NewOrder(id));
            await session.FlushAsync();
        }

        await using (var session = scenario.Factory.OpenSession())
        {
            session.Add(NewOrder(id));

            await Assert.That(async () => await session.FlushAsync()).Throws<PostgresException>();
        }

        var failed = log.WithEvent(TorporDiagnostics.StatementFailedEventId).Single();

        await Assert.That(failed.Level).IsEqualTo(LogLevel.Error);
        await Assert.That(failed.Exception).IsTypeOf<PostgresException>();
        await Assert.That(((PostgresException)failed.Exception!).SqlState).IsEqualTo("23505");
        await Assert.That(failed.Fields["Statement"]).IsEqualTo(InsertOrder);
        await Assert.That(failed.Fields["Parameters"]).IsEqualTo(MaskedInsert);
    }

    private static Order NewOrder(Guid id) =>
        new(
            OrderId.From(id),
            OrderNumber.From("2026-0042"),
            Money.From(99.9m, CurrencyCode.From("BRL"))
        );
}
