using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.QueryTexts;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Npgsql.Scenarios.Contexts;

/// <summary>
/// <c>[Query]</c> methods against PostgreSQL (ADR-0023, slice 3): each sends the statement the
/// criteria written by hand sends, and reads the rows SQL gives.
/// </summary>
public abstract class TextQueryScenarios(ScenarioDatabase database)
{
    /// <summary>The errands table, created with the rest of the scenario schema: tests run in parallel.</summary>
    public const string Ddl = """
        CREATE TABLE IF NOT EXISTS errands (
            id uuid PRIMARY KEY,
            code text NOT NULL,
            runner uuid
        );
        """;

    private static readonly CurrencyCode Currency = CurrencyCode.From("TXT");

    [Test]
    public async Task TheSampleQueriesReadTheRowsOfTheirCriteria()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var customer = new Customer(CustomerId.From(Guid.NewGuid()), "Text buyer");
        var small = NewOrder(10m, customer);
        var large = NewOrder(90m, customer);

        await SaveAsync(scenario, [customer], [small, large]);

        await using var session = scenario.Factory.OpenSession();
        var ordering = new OrderingSession(session);
        var ids = new[] { small.Id, large.Id };

        var (inStatus, inStatusSql) = await SentAsync(scenario, () =>
            ordering.Orders.InStatus(ids, OrderStatus.Draft)
        );

        var (_, writtenInStatusSql) = await SentAsync(scenario, () =>
            session
                .Query<Order>()
                .Where(
                    Restrictions.And(
                        OrderColumns.Id.In(ids),
                        OrderColumns.Status.Eq(OrderStatus.Draft)
                    )
                )
                .OrderBy(OrderColumns.Number)
                .OrderBy(OrderColumns.Id.Desc())
                .ListAsync()
        );

        var (largest, largestSql) = await SentAsync(scenario, () =>
            ordering.Orders.LargestOfCustomer(customer.Id, 50m, OrderAssociations.Lines)
        );

        await Assert.That(inStatusSql).IsEqualTo(writtenInStatusSql);
        await Assert.That(inStatus.Count).IsEqualTo(2);
        await Assert.That(largest.Single().Id).IsEqualTo(large.Id);
        await Assert.That(LazyCollections.IsInitialized(largest.Single().Lines)).IsTrue();
        await Assert.That(largestSql).Contains("\"total_amount\" >= $2");
        await Assert.That(largestSql).Contains("FROM \"order_lines\"");

        await DeleteAsync(scenario, [customer], [small, large]);
    }

    [Test]
    public async Task AValueObjectIsComparedOrderedAndTestedWithContainsAsCriteriaDo()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var first = ErrandCoded("a");
        var second = ErrandCoded("b");

        await SaveErrandsAsync(scenario, first, second);

        await using var session = scenario.Factory.OpenSession();
        var errands = new ErrandBoard(session).Errands;
        var codes = new[] { first.Code, second.Code };

        var (among, amongSql) = await SentAsync(scenario, () => errands.AmongCodes(codes));

        var (_, writtenSql) = await SentAsync(scenario, () =>
            session
                .Query<Errand>()
                .Where(ErrandColumns.Code.In(codes))
                .OrderBy(ErrandColumns.Code.Desc())
                .ListAsync()
        );

        await Assert.That(amongSql).IsEqualTo(writtenSql);

        await Assert
            .That(string.Join(",", among.Select(errand => errand.Id)))
            .IsEqualTo($"{second.Id},{first.Id}");

        await Assert.That((await errands.Coded(first.Code))!.Id).IsEqualTo(first.Id);
        await Assert.That(await errands.AmongCodes([])).IsEmpty();
    }

    [Test]
    public async Task ASelectReadsTheColumnsItsCriteriaProjectionReads()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var runner = Guid.NewGuid();
        var run = ErrandCoded("a-run", runner);
        var unassigned = ErrandCoded("b-unassigned");

        await SaveErrandsAsync(scenario, run, unassigned);

        await using var session = scenario.Factory.OpenSession();
        var errands = new ErrandBoard(session).Errands;
        var ids = new[] { run.Id, unassigned.Id };

        var (codes, codesSql) = await SentAsync(scenario, () => errands.CodesOf(ids));

        var (_, writtenSql) = await SentAsync(scenario, () =>
            session
                .Query<Errand>()
                .Where(ErrandColumns.Id.In(ids))
                .OrderBy(ErrandColumns.Code)
                .SetProjection(Projections.Property(ErrandColumns.Code))
                .ListAsync()
        );

        await Assert.That(codesSql).IsEqualTo(writtenSql);
        await Assert.That(codes.SequenceEqual([run.Code, unassigned.Code])).IsTrue();

        var runners = await errands.RunnersOf(ids);

        await Assert.That(runners.SequenceEqual([runner, null])).IsTrue();
        await Assert.That(await errands.IdOf(run.Code)).IsEqualTo(run.Id);
        await Assert.That(await errands.RunnerOf(unassigned.Code)).IsNull();

        await Assert
            .That(async () => await errands.IdOf(ErrandCode.From("nobody")))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("IdOf found no row");

        var (cards, cardsSql) = await SentAsync(scenario, () => errands.CardsOf(ids));

        await Assert.That(cardsSql).Contains("SELECT \"code\", \"runner\" FROM \"errands\"");

        await Assert
            .That(cards.SequenceEqual([new(run.Code, runner), new(unassigned.Code, null)]))
            .IsTrue();
    }

    [Test]
    public async Task AContainsQueryReadsThePageItsCriteriaRead()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var errands = new[] { ErrandCoded("page-a"), ErrandCoded("page-b"), ErrandCoded("page-c") };

        await SaveErrandsAsync(scenario, errands);

        await using var session = scenario.Factory.OpenSession();
        var board = new ErrandBoard(session).Errands;
        var codes = errands.Select(errand => errand.Code).ToArray();

        var (second, secondSql) = await SentAsync(scenario, () =>
            board.PageAmongCodes(codes, Page.Of(1, 1))
        );

        var (_, writtenSql) = await SentAsync(scenario, () =>
            session
                .Query<Errand>()
                .Where(ErrandColumns.Code.In(codes))
                .OrderBy(ErrandColumns.Code)
                .Skip(1)
                .Take(1)
                .ListAsync()
        );

        await Assert.That(secondSql).IsEqualTo(writtenSql);
        await Assert.That(second.Single().Id).IsEqualTo(errands[1].Id);
        await Assert.That(await board.PageAmongCodes(codes, Page.Of(3, 2))).IsEmpty();
        await Assert.That(await board.PageAmongCodes(codes, Page.Of(0, 0))).IsEmpty();
    }

    [Test]
    public async Task ASignatureListReadsThePageItsCriteriaRead()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var runner = Guid.NewGuid();
        var run = new[] { ErrandCoded("run-a", runner), ErrandCoded("run-b", runner) };

        await SaveErrandsAsync(scenario, run);

        await using var session = scenario.Factory.OpenSession();
        var board = new ErrandBoard(session).Errands;

        var (all, allSql) = await SentAsync(scenario, () => board.RunBy(runner, Page.Of(0, 5)));

        var (_, writtenSql) = await SentAsync(scenario, () =>
            session
                .Query<Errand>()
                .Where(ErrandColumns.Runner.Eq(runner))
                .Skip(0)
                .Take(5)
                .ListAsync()
        );

        await Assert.That(allSql).IsEqualTo(writtenSql);
        await Assert.That(Listed(all)).IsEqualTo(Listed(run));
        await Assert.That((await board.RunBy(runner, Page.Of(1, 5))).Count).IsEqualTo(1);
    }

    [Test]
    public async Task ASelectIsPagedAndFilteredThroughAFunction()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var assigned = ErrandCoded("select-a", Guid.NewGuid());
        var first = ErrandCoded("select-b");
        var second = ErrandCoded("select-c");

        await SaveErrandsAsync(scenario, assigned, first, second);

        await using var session = scenario.Factory.OpenSession();
        var errands = new ErrandBoard(session).Errands;
        var codes = new[] { assigned.Code, first.Code, second.Code };
        var ids = new[] { assigned.Id, first.Id, second.Id };

        var page = await errands.PageOfCodes(codes, Page.Of(1, 1));
        var notRun = await errands.CodesNotRun(ids, Guid.NewGuid());

        await Assert.That(page.SequenceEqual([first.Code])).IsTrue();
        await Assert.That(notRun.SequenceEqual([first.Code, second.Code])).IsTrue();
    }

    [Test]
    public async Task ARowWithANullKeyShowsWhatSqlDoesWithInequality()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var runner = Guid.NewGuid();
        var byRunner = ErrandCoded("by-runner", runner);
        var byOther = ErrandCoded("by-other", Guid.NewGuid());
        var unassigned = ErrandCoded("unassigned");

        await SaveErrandsAsync(scenario, byRunner, byOther, unassigned);

        await using var session = scenario.Factory.OpenSession();
        var errands = new ErrandBoard(session).Errands;
        var ids = new[] { byRunner.Id, byOther.Id, unassigned.Id };

        var notRunBy = await errands.NotRunBy(ids, runner);
        var orUnassigned = await errands.NotRunByOrUnassigned(ids, runner);

        // C# would keep the unassigned errand in the first too: SQL drops it, as TORP0230 says.
        await Assert.That(notRunBy.Single().Id).IsEqualTo(byOther.Id);
        await Assert.That(orUnassigned.Count).IsEqualTo(2);
        await Assert.That(await errands.CountUnassigned(ids)).IsEqualTo(1L);
    }

    /// <summary>Each test TORP0230 tells a query to write reads the rows it says it reads.</summary>
    [Test]
    public async Task TheAdviceForNullRowsKeepsOrDropsThemAsItSays()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var runner = Guid.NewGuid();
        var other = Guid.NewGuid();
        var byRunner = ErrandCoded("advice-runner", runner);
        var byOther = ErrandCoded("advice-other", other);
        var unassigned = ErrandCoded("advice-unassigned");

        await SaveErrandsAsync(scenario, byRunner, byOther, unassigned);

        await using var session = scenario.Factory.OpenSession();
        var errands = new ErrandBoard(session).Errands;
        var ids = new[] { byRunner.Id, byOther.Id, unassigned.Id };
        var code = byOther.Code;

        // '!=', and '==' under a '!': the warned query, then each test its message gives.
        var kept = Listed([byOther, unassigned]);
        var assigned = Listed([byOther]);

        await Assert.That(Listed(await errands.NotRunByOrUnassigned(ids, runner))).IsEqualTo(kept);

        await Assert
            .That(Listed(await errands.AssignedButNotRunBy(ids, runner)))
            .IsEqualTo(assigned);

        await Assert.That(Listed(await errands.NegatedRunner(ids, runner))).IsEqualTo(assigned);

        await Assert
            .That(Listed(await errands.NegatedRunnerOrUnassigned(ids, runner)))
            .IsEqualTo(kept);

        await Assert
            .That(Listed(await errands.NegatedRunnerAssigned(ids, runner)))
            .IsEqualTo(assigned);

        // Under a '!' beside another test, which keeps out the errand it names.
        await Assert.That(await errands.NeitherCodedNorRunBy(ids, code, runner)).IsEmpty();

        await Assert
            .That(Listed(await errands.NeitherCodedNorRunByOrUnassigned(ids, code, runner)))
            .IsEqualTo(Listed([unassigned]));

        await Assert.That(await errands.NeitherCodedNorRunByAssigned(ids, code, runner)).IsEmpty();

        // A null test elsewhere in the clause that leaves the null row dropped.
        var run = Listed([byRunner, byOther]);

        await Assert.That(Listed(await errands.NotRunByOrRun(ids, runner))).IsEqualTo(run);

        await Assert
            .That(Listed(await errands.NotRunByOrRunKeepingUnassigned(ids, runner)))
            .IsEqualTo(Listed([byRunner, byOther, unassigned]));

        await Assert.That(Listed(await errands.NotRunByOrRunAssigned(ids, runner))).IsEqualTo(run);

        // Not warned: the other test drops the null row in C# too.
        await Assert
            .That(Listed(await errands.RunByTheOther(ids, runner, other)))
            .IsEqualTo(assigned);
    }

    private static string Listed(IEnumerable<Errand> errands) =>
        string.Join(",", errands.Select(errand => errand.Id).Order());

    private static Errand ErrandCoded(string prefix, Guid? runner = null) =>
        new(Guid.NewGuid(), ErrandCode.From($"{prefix}-{Guid.NewGuid():N}"), runner);

    private static async Task SaveErrandsAsync(NpgsqlScenario scenario, params Errand[] errands)
    {
        await using var session = scenario.Factory.OpenSession();
        var board = new ErrandBoard(session);

        foreach (var errand in errands)
        {
            board.Errands.Add(errand);
        }

        await board.FlushAsync();
    }

    private static Order NewOrder(decimal amount, Customer? customer = null)
    {
        var order = new Order(
            OrderId.From(Guid.NewGuid()),
            OrderNumber.From($"TXT-{Guid.NewGuid():N}"),
            Money.From(amount, Currency)
        );

        if (customer is not null)
        {
            order.PlaceFor(customer);
        }

        return order;
    }

    private static async Task SaveAsync(
        NpgsqlScenario scenario,
        IReadOnlyList<Customer> customers,
        IReadOnlyList<Order> orders
    )
    {
        await using var session = scenario.Factory.OpenSession();
        var ordering = new OrderingSession(session);

        foreach (var customer in customers)
        {
            ordering.Customers.Add(customer);
        }

        foreach (var order in orders)
        {
            ordering.Orders.Add(order);
        }

        await ordering.FlushAsync();
    }

    private static async Task DeleteAsync(
        NpgsqlScenario scenario,
        IReadOnlyList<Customer> customers,
        IReadOnlyList<Order> orders
    )
    {
        await using var session = scenario.Factory.OpenSession();
        var ordering = new OrderingSession(session);

        foreach (var order in orders)
        {
            ordering.Orders.Delete((await ordering.Orders.GetAsync(order.Id))!);
        }

        foreach (var customer in customers)
        {
            ordering.Customers.Delete((await ordering.Customers.GetAsync(customer.Id))!);
        }

        await ordering.FlushAsync();
    }

    /// <summary>A call's result and the statements it sent.</summary>
    private static async Task<(TResult Result, string Sql)> SentAsync<TResult>(
        NpgsqlScenario scenario,
        Func<ValueTask<TResult>> call
    )
    {
        var before = scenario.Statements.Length;
        var result = await call();

        return (result, scenario.Statements[before..].Trim());
    }
}
