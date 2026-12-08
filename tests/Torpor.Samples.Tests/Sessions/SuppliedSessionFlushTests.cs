using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// ADR-0018, Decision 4: the supplied transaction is the session's user transaction for its whole
/// life. Every flush and every statement enlists in it, no implicit transaction ever begins, and
/// the flush modes keep their meaning for Torpor's own statements.
/// </summary>
public sealed class SuppliedSessionFlushTests
{
    private static readonly Guid FirstId = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid SecondId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid ThirdId = Guid.Parse("8f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushOfOneWriteJoinsTheSuppliedTransactionAndNeverEndsIt(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (session, transaction) = Open(scenario);

        await using var disposable = session;

        session.Add(SessionScenario.NewOrder(FirstId));
        await session.Flush(api);

        var command = scenario.Database.Commands.Single();

        await Assert.That(command.Sql).StartsWith("INSERT INTO");
        await Assert.That(command.InTransaction).IsTrue();
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin");
        await Assert.That(transaction.Commits + transaction.Rollbacks).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushOfSeveralWritesIsOneBatchInTheSuppliedTransaction(SessionApi api)
    {
        var scenario = new SessionScenario(batching: WriteBatching.Atomic);
        var (session, _) = Open(scenario);

        await using var disposable = session;

        session.Add(SessionScenario.NewOrder(FirstId));
        session.Add(SessionScenario.NewOrder(SecondId));
        await session.Flush(api);

        await Assert.That(scenario.Database.Batches).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert
            .That(scenario.Database.Commands.All(command => command.InTransaction))
            .IsTrue();
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UnderAutoEveryTorporStatementFlushesFirstInsideTheSuppliedTransaction(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        var (session, _) = Open(scenario);

        await using var disposable = session;

        session.Add(SessionScenario.NewOrder(FirstId));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondId, "draft", null, null));
        scenario.Database.ReturnsRow(OrderRows.Columns(ThirdId, "draft", null, null));

        var criteria = session.Query<Order>().Where(OrderColumns.Id.Eq(OrderId.From(SecondId)));
        var listed = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

        var native = session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>();
        var read = await native.List(api);

        _ = await session.CreateSQLQuery($"UPDATE orders SET notes = NULL").ExecuteUpdate(api);

        var sql = string.Join(
            ",",
            scenario.Database.Commands.Select(command => command.Sql.Split(' ')[0])
        );

        await Assert.That(sql).IsEqualTo("INSERT,SELECT,SELECT,UPDATE");
        await Assert
            .That(scenario.Database.Commands.All(command => command.InTransaction))
            .IsTrue();
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin");

        // Rows join the identity map as they are read: nothing is staged inside a user's transaction.
        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(SecondId)))
            .IsSameReferenceAs(listed.Single());
        await Assert
            .That(await session.Get<Order, OrderId>(api, OrderId.From(ThirdId)))
            .IsSameReferenceAs(read.Single());
    }

    [Test]
    [MatrixDataSource]
    public async Task UnderCommitAndManualNothingFlushesBeforeAQueryAndAnExplicitFlushWrites(
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(FlushMode.Commit, FlushMode.Manual)] FlushMode mode
    )
    {
        var scenario = new SessionScenario();
        var (session, _) = Open(scenario);

        await using var disposable = session;

        session.FlushMode = mode;
        session.Add(SessionScenario.NewOrder(FirstId));
        scenario.Database.ReturnsRow(OrderRows.Columns(SecondId, "draft", null, null));

        _ = await session.CreateSQLQuery($"SELECT * FROM orders").AddEntity<Order>().List(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands[0].Sql).StartsWith("SELECT");

        await session.Flush(api);

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].Sql).StartsWith("INSERT INTO");
        await Assert.That(scenario.Database.Commands[1].InTransaction).IsTrue();
        await Assert.That(scenario.Database.Events).IsEqualTo("open,begin");
    }

    private static (ISession Session, Fakes.FakeTransaction Transaction) Open(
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
