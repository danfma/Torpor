using System;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// ADR-0018, Decisions 1 and 2: <c>WithOptions()</c> opens a session over the application's
/// connection and transaction only when both are supplied, open, of the factory's provider and
/// belonging to each other; every refusal comes before the session exists and before any driver
/// call that sends something.
/// </summary>
public sealed class SuppliedSessionOpeningTests
{
    private static readonly Guid FirstId = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");
    private static readonly Guid SecondId = Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    public async Task AConnectionWithoutItsTransactionIsRefused()
    {
        var scenario = new SessionScenario();
        var (connection, _) = Application(scenario.Database);

        await Assert
            .That(() => scenario.Factory.WithOptions().Connection(connection).OpenSession())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Supply both the connection and its transaction");
    }

    [Test]
    public async Task ATransactionWithoutItsConnectionIsRefused()
    {
        var scenario = new SessionScenario();
        var (_, transaction) = Application(scenario.Database);

        await Assert
            .That(() => scenario.Factory.WithOptions().Transaction(transaction).OpenSession())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Supply both the connection and its transaction");
    }

    [Test]
    public async Task NullsAreRefusedByTheirMembers()
    {
        var scenario = new SessionScenario();
        var builder = scenario.Factory.WithOptions();

        await Assert.That(() => builder.Connection(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => builder.Transaction(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task AConnectionOfAnotherDriverIsRefused()
    {
        var scenario = new SessionScenario();
        var (_, transaction) = Application(scenario.Database);
        var foreign = new ForeignConnection();

        await Assert
            .That(() =>
                scenario
                    .Factory.WithOptions()
                    .Connection(foreign)
                    .Transaction(transaction)
                    .OpenSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is not a connection of the factory's provider");
    }

    [Test]
    public async Task AClosedConnectionIsRefusedAndNeverOpened()
    {
        var scenario = new SessionScenario();
        var (connection, transaction) = Application(scenario.Database);

        connection.Close();

        var opens = connection.Opens;

        await Assert
            .That(() =>
                scenario
                    .Factory.WithOptions()
                    .Connection(connection)
                    .Transaction(transaction)
                    .OpenSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("The supplied connection must be open");

        await Assert.That(connection.Opens).IsEqualTo(opens);
    }

    [Test]
    public async Task ATransactionOfAnotherConnectionIsRefused()
    {
        var scenario = new SessionScenario();
        var (connection, _) = Application(scenario.Database);
        var (_, foreignTransaction) = Application(scenario.Database);

        await Assert
            .That(() =>
                scenario
                    .Factory.WithOptions()
                    .Connection(connection)
                    .Transaction(foreignTransaction)
                    .OpenSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("does not belong to the supplied connection");
    }

    [Test]
    public async Task ATransactionWithNoConnectionIsRefused()
    {
        var scenario = new SessionScenario();
        var (connection, transaction) = Application(scenario.Database);

        transaction.ReportsConnection(null);

        await Assert
            .That(() =>
                scenario
                    .Factory.WithOptions()
                    .Connection(connection)
                    .Transaction(transaction)
                    .OpenSession()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("does not belong to the supplied connection");
    }

    [Test]
    public async Task ABuilderWithNeitherOpensAnOwnedSession()
    {
        var scenario = new SessionScenario();
        var database = scenario.Database;
        var created = database.ConnectionsCreated;

        await using var session = scenario.Factory.WithOptions().OpenSession();

        session.Add(SessionScenario.NewOrder(FirstId));
        session.Add(SessionScenario.NewOrder(SecondId));
        session.Flush();

        // Its own connection, its own implicit transaction around the two writes.
        await Assert.That(database.ConnectionsCreated).IsEqualTo(created + 1);
        await Assert.That(database.Events).IsEqualTo("open,begin,commit");
    }

    [Test]
    public async Task OneBuilderOpensTwoWorkingSessions()
    {
        var scenario = new SessionScenario();
        var (connection, transaction) = Application(scenario.Database);
        var builder = scenario
            .Factory.WithOptions()
            .Connection(connection)
            .Transaction(transaction);

        using (var first = builder.OpenSession())
        {
            first.Add(SessionScenario.NewOrder(FirstId));
            first.Flush();
        }

        using (var second = builder.OpenSession())
        {
            second.Add(SessionScenario.NewOrder(SecondId));
            second.Flush();
        }

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[0].InTransaction).IsTrue();
        await Assert.That(scenario.Database.Commands[1].InTransaction).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OpeningSendsNothingToTheDatabase(SessionApi api)
    {
        var scenario = new SessionScenario();
        var (connection, transaction) = Application(scenario.Database);
        var events = scenario.Database.Events;

        var session = scenario
            .Factory.WithOptions()
            .Connection(connection)
            .Transaction(transaction)
            .OpenSession();

        await Assert.That(scenario.Database.Events).IsEqualTo(events);
        await Assert.That(scenario.Database.Commands).IsEmpty();

        await session.Close(api);
    }

    /// <summary>The application's own open connection and transaction, as plain ADO.NET.</summary>
    internal static (FakeConnection Connection, FakeTransaction Transaction) Application(
        FakeDatabase database,
        FakeConnection? sharing = null
    )
    {
        var connection = sharing ?? new FakeConnection(database);

        if (sharing is null)
        {
            connection.Open();
        }

        var transaction = (FakeTransaction)connection.BeginTransaction();

        return (connection, transaction);
    }

    /// <summary>A connection of a driver other than the factory's, already open.</summary>
    private sealed class ForeignConnection : DbConnection
    {
        [AllowNull]
        public override string ConnectionString { get; set; } = "foreign";

        public override string Database => "foreign";

        public override string DataSource => "foreign";

        public override string ServerVersion => "0";

        public override ConnectionState State => ConnectionState.Open;

        public override void ChangeDatabase(string databaseName) { }

        public override void Close() { }

        public override void Open() { }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    }
}
