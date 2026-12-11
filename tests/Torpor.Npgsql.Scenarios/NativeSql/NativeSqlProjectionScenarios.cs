using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.NativeSql.Projections;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.NativeSql;

/// <summary>
/// Native SQL projected into DTOs against a real PostgreSQL (ADR-0006, Decision 7):
/// <c>SetResultTransformer(Transformers.AliasToBean&lt;T&gt;())</c>, whose calls the generator
/// replaced in this project, reads rows through the generated projection with no reflection. A
/// suite inherits them with <c>[InheritsTests]</c> and supplies the database, so they run under
/// JIT and Native AOT.
/// </summary>
public abstract class NativeSqlProjectionScenarios
{
    private const string SelectOrder =
        "SELECT \"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\" "
        + "FROM \"orders\" WHERE \"id\" = $1";

    /// <summary>One transformer for every session and thread of these scenarios, as NHibernate users keep one.</summary>
    private static readonly ResultTransformer<OrderSummary> Summaries =
        Transformers.AliasToBean<OrderSummary>();

    private readonly ScenarioDatabase _database;

    protected NativeSqlProjectionScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ListProjectsEveryRowIntoANewDto(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        await scenario.Orders.InsertAsync(first, "placed", null);
        await scenario.Orders.InsertAsync(second, "draft", "fragile");

        var summaries = await session
            .CreateSQLQuery(
                $"SELECT id, number, status, notes, placed_at, total_amount FROM orders WHERE id IN ({first}, {second}) ORDER BY id = {second}"
            )
            .SetResultTransformer(Summaries)
            .List(api);

        await Assert.That(summaries).Count().IsEqualTo(2);
        await Assert.That(summaries[0].Id).IsEqualTo(first);
        await Assert.That(summaries[0].Number).IsEqualTo(OrderNumber.From("2026-0042"));
        await Assert.That(summaries[0].Status).IsEqualTo(OrderStatus.Placed);
        await Assert.That(summaries[0].Notes).IsNull();
        await Assert.That(summaries[0].TotalAmount).IsEqualTo(99.9m);
        await Assert.That(summaries[1].Status).IsEqualTo(OrderStatus.Draft);
        await Assert.That(summaries[1].Notes).IsEqualTo("fragile");
        await Assert.That(summaries[1].Channel).IsEqualTo(OrderSummary.DefaultChannel);
        await Assert.That(summaries[1].Lines).IsEqualTo(OrderSummary.UnknownLines);
    }

    /// <summary>ADR-0030, Decision 1: a <c>uint?</c> member reads a row's <c>xmin</c>, and a NULL as null.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AUintMemberReadsTheRowVersionOrNull(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", null);

        var rows = await session
            .CreateSQLQuery(
                $"SELECT id, xmin AS row_version FROM orders WHERE id = {id} UNION ALL SELECT {id}, NULL::xid"
            )
            .SetResultTransformer(Transformers.AliasToBean<VersionedOrder>())
            .List(api);
        var version = await session
            .CreateSQLQuery($"SELECT xmin FROM orders WHERE id = {id}")
            .UniqueResult<uint>(api);

        await Assert.That(rows).Count().IsEqualTo(2);
        await Assert.That(rows[0].RowVersion).IsEqualTo(version);
        await Assert.That(rows[1].RowVersion).IsNull();
    }

    /// <summary>
    /// A column fills the member of its name or snake_case name, whatever the order and the case;
    /// a column of an optional parameter or a settable property replaces the default.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ColumnsMatchMembersByNameOrSnakeCaseNameInAnyOrder(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", "kept");

        var summary = await session
            .CreateSQLQuery(
                $"""
                SELECT 3::bigint AS lines, 'phone' AS "CHANNEL", total_amount AS "TotalAmount",
                       now() AS "PlacedAt", notes, status AS "Status", id, number AS "NUMBER"
                FROM orders WHERE id = {id}
                """
            )
            .SetResultTransformer(Summaries)
            .UniqueResult(api);

        await Assert.That(summary!.Id).IsEqualTo(id);
        await Assert.That(summary.Channel).IsEqualTo("phone");
        await Assert.That(summary.Lines).IsEqualTo(3);
        await Assert.That(summary.PlacedAt).IsNotNull();
        await Assert.That(summary.Notes).IsEqualTo("kept");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultGivesNullForNoRowAndThrowsForTwo(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        await scenario.Orders.InsertAsync(first, "placed", null);
        await scenario.Orders.InsertAsync(second, "placed", null);

        var none = await SummariesOf(session, Guid.NewGuid(), Guid.NewGuid()).UniqueResult(api);

        await Assert.That(none).IsNull();

        await Assert
            .That(async () => await SummariesOf(session, first, second).UniqueResult(api))
            .Throws<NonUniqueResultException>();
    }

    /// <summary>
    /// A projected row is a plain object: the session tracks nothing, so getting the order still
    /// selects it, and the pending writes were flushed before the query, as for any native read.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AProjectionSeesThePendingWritesAndTracksNothing(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var id = Guid.NewGuid();

        await using (var writing = scenario.Factory.OpenSession())
        {
            writing.Add(
                new Order(
                    OrderId.From(id),
                    OrderNumber.From("2026-0600"),
                    Money.From(12.5m, CurrencyCode.From("BRL"))
                )
            );

            var pending = await SummariesOf(writing, id, id).List(api);

            await Assert.That(pending.Single().TotalAmount).IsEqualTo(12.5m);
        }

        await using var session = scenario.Factory.OpenSession();
        var summary = await SummariesOf(session, id, id).UniqueResult(api);
        var order = await session.Get<Order, OrderId>(api, OrderId.From(id));

        await Assert.That(summary!.Id).IsEqualTo(order!.Id.Value);
        await Assert.That(scenario.Statements).EndsWith(SelectOrder);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullInANonNullableMemberThrowsNamingTheMemberAndTheColumn(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        await scenario.Orders.InsertAsync(id, "placed", null);

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery(
                        $"SELECT id, number, status, notes, placed_at, NULL::numeric AS total_amount FROM orders WHERE id = {id}"
                    )
                    .SetResultTransformer(Summaries)
                    .List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Column 'total_amount' is NULL but member 'TotalAmount'");
    }

    /// <summary>Checked once the statement executed and before the first row, so with no row too.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnExtraOrAMissingColumnThrowsBeforeTheFirstRow(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery(
                        $"SELECT id, number, status, notes, placed_at, total_amount, version FROM orders WHERE 1 = 0"
                    )
                    .SetResultTransformer(Summaries)
                    .List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Column 'version' matches no member");

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery(
                        $"SELECT id, number, notes, placed_at, total_amount FROM orders WHERE 1 = 0"
                    )
                    .SetResultTransformer(Summaries)
                    .List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no column for 'Status'");
    }

    /// <summary>
    /// A member the factory cannot read from one column fails from the call: nothing is sent, and
    /// the pending insert stays pending.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AComponentOrAmbiguousMemberThrowsBeforeAnyStatementIsSent(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var id = Guid.NewGuid();

        session.Add(
            new Order(
                OrderId.From(id),
                OrderNumber.From("2026-0601"),
                Money.From(1m, CurrencyCode.From("BRL"))
            )
        );

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT total_amount AS total FROM orders")
                    .SetResultTransformer(Transformers.AliasToBean<PricedOrder>())
                    .List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Member 'Total'");

        // The scenario factory registers two converters for OrderId: ambiguous, like a component.
        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT id FROM orders")
                    .SetResultTransformer(Transformers.AliasToBean<IdentifiedOrder>())
                    .UniqueResult(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Member 'Id'")
            .And.WithMessageContaining("ambiguous");

        await Assert.That(scenario.Statements).IsEqualTo("");
        await Assert.That(await scenario.Orders.FindAsync(id)).IsNull();
    }

    /// <summary>The shared transformer holds no session state: sessions on several threads use it at once.</summary>
    [Test]
    public async Task OneTransformerServesConcurrentSessions()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        var ids = Enumerable.Range(0, 8).Select(_ => Guid.NewGuid()).ToArray();

        foreach (var id in ids)
        {
            await scenario.Orders.InsertAsync(id, "placed", id.ToString());
        }

        var notes = await Task.WhenAll(
            ids.Select(id =>
                Task.Run(async () =>
                {
                    await using var session = scenario.Factory.OpenSession();
                    var summary = await SummariesOf(session, id, id).UniqueResultAsync();

                    return summary!.Notes;
                })
            )
        );

        await Assert
            .That(string.Join(",", notes))
            .IsEqualTo(string.Join(",", ids.Select(id => id.ToString())));
    }

    private static ISQLQuery<OrderSummary> SummariesOf(ISession session, Guid first, Guid second) =>
        session
            .CreateSQLQuery(
                $"SELECT id, number, status, notes, placed_at, total_amount FROM orders WHERE id IN ({first}, {second})"
            )
            .SetResultTransformer(Summaries);
}
