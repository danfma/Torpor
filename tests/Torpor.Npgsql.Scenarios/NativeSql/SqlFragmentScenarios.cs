using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.NativeSql;

/// <summary>
/// Native queries composed from <see cref="SqlFragment"/> parts against a real PostgreSQL (ADR-0042),
/// under JIT and Native AOT. Every test reads the rows of tenants of its own.
/// </summary>
public abstract class SqlFragmentScenarios
{
    internal const string Ddl = """
        CREATE TABLE IF NOT EXISTS fragment_orders (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            number text NOT NULL,
            status text NOT NULL,
            total_amount numeric NOT NULL,
            customer_id uuid NOT NULL,
            placed_at timestamp with time zone NOT NULL
        );
        """;

    private static readonly string[] Numbers = ["1", "2", "3", "4"];

    private static readonly DateTimeOffset Day = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly ScenarioDatabase _database;

    protected SqlFragmentScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    [MatrixDataSource]
    public async Task EachCombinationOfFiltersReturnsItsRows(
        [Matrix] bool byStatus,
        [Matrix] bool byTotal,
        [Matrix] bool byCustomer
    )
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var tenant = Guid.NewGuid();
        var customer = Guid.NewGuid();

        await InsertAsync(tenant, "1", "placed", 100, customer, 1);
        await InsertAsync(tenant, "2", "draft", 100, customer, 2);
        await InsertAsync(tenant, "3", "placed", 1, customer, 3);
        await InsertAsync(tenant, "4", "placed", 100, Guid.NewGuid(), 4);
        await InsertAsync(Guid.NewGuid(), "5", "placed", 100, customer, 5);

        var search = new OrderSearch(
            byStatus ? "placed" : null,
            byTotal ? 50 : null,
            byCustomer ? [customer] : [],
            NewestFirst: false
        );

        var expected = Numbers
            .Where(number => !byStatus || number != "2")
            .Where(number => !byTotal || number != "3")
            .Where(number => !byCustomer || number != "4");

        var found = await SearchAsync(session, tenant, search);

        await Assert.That(string.Join(",", found)).IsEqualTo(string.Join(",", expected));
    }

    [Test]
    public async Task TheOrderAndTheStatementFollowTheSearch()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var tenant = Guid.NewGuid();
        var customer = Guid.NewGuid();

        await InsertAsync(tenant, "1", "placed", 100, customer, 1);
        await InsertAsync(tenant, "2", "placed", 100, customer, 2);

        var found = await SearchAsync(
            session,
            tenant,
            new OrderSearch("placed", null, [customer], NewestFirst: true)
        );

        await Assert.That(string.Join(",", found)).IsEqualTo("2,1");

        await Assert
            .That(scenario.Statements)
            .IsEqualTo(
                "SELECT o.number FROM fragment_orders o WHERE (o.tenant_id = $1) AND (o.status = $2) AND (o.customer_id = ANY($3)) ORDER BY o.placed_at DESC, o.id LIMIT $4"
            );
    }

    [Test]
    public async Task AnOrPartBesideTheTenantPredicateReturnsNoForeignRow()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var tenant = Guid.NewGuid();

        await InsertAsync(tenant, "1", "placed", 1, Guid.NewGuid(), 1);
        await InsertAsync(Guid.NewGuid(), "2", "draft", 1, Guid.NewGuid(), 2);

        var either = SqlFragment.Of($"o.status = {"draft"} OR o.number = {"1"}");
        var where = SqlFragment.Where(SqlFragment.Of($"o.tenant_id = {tenant}"), either);

        var found = await session
            .CreateSQLQuery($"SELECT o.number FROM fragment_orders o {where}")
            .ListAsync<string>();

        await Assert.That(string.Join(",", found)).IsEqualTo("1");
    }

    [Test]
    public async Task ACommentInAPartHidesNothingThatFollows()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var tenant = Guid.NewGuid();

        await InsertAsync(tenant, "1", "placed", 1, Guid.NewGuid(), 1);
        await InsertAsync(Guid.NewGuid(), "2", "placed", 1, Guid.NewGuid(), 2);

        var positive = SqlFragment.Of($"o.total_amount > {0m} -- why");

        var found = await session
            .CreateSQLQuery(
                $"SELECT o.number FROM fragment_orders o WHERE {positive} AND o.tenant_id = {tenant}"
            )
            .ListAsync<string>();

        await Assert.That(string.Join(",", found)).IsEqualTo("1");
    }

    [Test]
    public async Task AStatelessSessionSplicesTheSameFragment()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenStatelessSession();
        var tenant = Guid.NewGuid();

        await InsertAsync(tenant, "1", "placed", 1, Guid.NewGuid(), 1);

        var where = SqlFragment.Where(SqlFragment.Of($"o.tenant_id = {tenant}"));

        var count = await session
            .CreateSQLQuery($"SELECT count(*) FROM fragment_orders o {where}")
            .UniqueResultAsync<long>();

        await Assert.That(count).IsEqualTo(1L);
    }

    /// <summary>ADR-0042, Decision 4: an interface of fragments is refused late, by the driver.</summary>
    [Test]
    public async Task AnEnumerableOfFragmentsIsRefusedByTheDriverAtExecution()
    {
        await using var scenario = NpgsqlScenario.Open(_database);
        await using var session = scenario.Factory.OpenSession();
        var parts = Enumerable.Repeat(SqlFragment.Of($"a"), 1);
        var query = session.CreateSQLQuery($"SELECT {parts}");

        await Assert
            .That(async () => await query.ListAsync<string>())
            .Throws<InvalidCastException>();
    }

    private static Task<IList<string?>> SearchAsync(
        ISession session,
        Guid tenantId,
        OrderSearch search
    )
    {
        var where = search.Filter(tenantId);
        var order = search.Order();
        var pageSize = 10;

        return session
            .CreateSQLQuery(
                $"SELECT o.number FROM fragment_orders o {where} ORDER BY {order} LIMIT {pageSize}"
            )
            .ListAsync<string>()
            .AsTask();
    }

    private async Task InsertAsync(
        Guid tenantId,
        string number,
        string status,
        decimal total,
        Guid customerId,
        int day
    )
    {
        await using var command = _database.DataSource.CreateCommand(
            "INSERT INTO fragment_orders (id, tenant_id, number, status, total_amount, customer_id, placed_at) "
                + "VALUES ($1, $2, $3, $4, $5, $6, $7)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = Guid.NewGuid() });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantId });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = number });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = status });
        command.Parameters.Add(new NpgsqlParameter<decimal> { TypedValue = total });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = customerId });

        command.Parameters.Add(
            new NpgsqlParameter<DateTimeOffset> { TypedValue = Day.AddDays(day) }
        );

        await command.ExecuteNonQueryAsync();
    }
}
