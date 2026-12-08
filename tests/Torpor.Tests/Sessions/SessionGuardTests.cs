using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Queries;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions;

/// <summary>
/// Every entry point that reaches the driver, sync and async, while the session's
/// <see cref="OpenReaderGuard"/> records an executing statement (ADR-0006, Decision 11): each one
/// is refused before any I/O; the queries and <c>GetAsync</c> throw from the call, even with a
/// token already cancelled, and dispose their command; what needs no connection stays allowed.
/// </summary>
public sealed class SessionGuardTests
{
    private const string Executing = "still executing";

    [Test]
    public async Task SyncEntryPointsAreRefusedBeforeAnyIo()
    {
        var (driver, session) = Open();

        Guard(session).Enter();

        await Refused(() => session.CreateSQLQuery($"SELECT 1").UniqueResult<int>());
        await Refused(() => session.CreateSQLQuery($"SELECT 1").List<int>());
        await Refused(() => session.CreateSQLQuery($"UPDATE t SET a = 1").ExecuteUpdate());
        await Refused(() =>
            session.CreateSQLQuery($"SELECT * FROM widgets").AddEntity<Widget>().List()
        );
        await Refused(() =>
            session.CreateSQLQuery($"SELECT * FROM widgets").AddEntity<Widget>().UniqueResult()
        );
        await Refused(() => session.Get<Widget, string>("missing"));
        await Refused(session.Flush);
        await Refused(() => session.BeginTransaction());
        await Refused(session.Dispose);

        await Assert.That(driver.Events).IsEqualTo("");
        await Assert.That(driver.CommandsDisposed).IsEqualTo(5);

        Guard(session).Exit();
        session.Dispose();
    }

    [Test]
    public async Task AsyncQueriesAndGetAsyncThrowFromTheCallEvenWithACancelledToken()
    {
        var (driver, session) = Open();
        using var cancelled = new CancellationTokenSource();

        await cancelled.CancelAsync();
        Guard(session).Enter();

        await ThrowsFromCall(() =>
            session.CreateSQLQuery($"SELECT 1").UniqueResultAsync<int>(cancelled.Token)
        );
        await ThrowsFromCall(() =>
            session.CreateSQLQuery($"SELECT 1").ListAsync<int>(cancelled.Token)
        );
        await ThrowsFromCall(() =>
            session.CreateSQLQuery($"UPDATE t SET a = 1").ExecuteUpdateAsync(cancelled.Token)
        );
        await ThrowsFromCall(() =>
            session
                .CreateSQLQuery($"SELECT * FROM widgets")
                .AddEntity<Widget>()
                .ListAsync(cancelled.Token)
        );
        await ThrowsFromCall(() =>
            session.CreateSQLQuery($"SELECT * FROM widgets").AddEntity<Widget>().UniqueResultAsync()
        );
        await ThrowsFromCall(() => session.GetAsync<Widget, string>("missing"));

        await Assert.That(driver.Events).IsEqualTo("");
        await Assert.That(driver.CommandsDisposed).IsEqualTo(5);

        Guard(session).Exit();
        await session.DisposeAsync();
    }

    [Test]
    public async Task AsyncFlushTransactionAndDisposeAreRefusedBeforeAnyIo()
    {
        var (driver, session) = Open();

        Guard(session).Enter();

        await Assert
            .That(async () => await session.FlushAsync())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Executing);
        await Assert
            .That(async () => await session.BeginTransactionAsync())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Executing);
        await Assert
            .That(async () => await session.DisposeAsync())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Executing);
        await Assert.That(driver.Events).IsEqualTo("");

        Guard(session).Exit();
        await session.DisposeAsync();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnActiveTransactionCannotBeEndedOrDisposedWhileAStatementExecutes(
        bool asynchronous
    )
    {
        var (driver, session) = Open();
        var transaction = session.BeginTransaction();

        Guard(session).Enter();

        if (asynchronous)
        {
            await Assert
                .That(async () => await transaction.CommitAsync())
                .Throws<InvalidOperationException>()
                .WithMessageContaining(Executing);
            await Assert
                .That(async () => await transaction.RollbackAsync())
                .Throws<InvalidOperationException>()
                .WithMessageContaining(Executing);
            await Assert
                .That(async () => await transaction.DisposeAsync())
                .Throws<InvalidOperationException>()
                .WithMessageContaining(Executing);
        }
        else
        {
            await Refused(transaction.Commit);
            await Refused(transaction.Rollback);
            await Refused(transaction.Dispose);
        }

        await Assert.That(driver.Events).IsEqualTo("open,begin");

        Guard(session).Exit();
        transaction.Commit();
        transaction.Dispose();
        session.Dispose();
    }

    [Test]
    public async Task ACompletedTransactionsDisposeAndConnectionFreeCallsStayAllowed()
    {
        var (_, session) = Open();
        var transaction = session.BeginTransaction();
        var widget = new Widget("a", "added");

        transaction.Commit();
        Guard(session).Enter();

        transaction.Dispose();
        session.Add(widget);

        await Assert.That(session.Get<Widget, string>("a")).IsSameReferenceAs(widget);

        session.FlushMode = FlushMode.Manual;
        Guard(session).Exit();
        session.Dispose();
    }

    private static (ScriptedDriver Driver, ISession Session) Open()
    {
        var driver = new ScriptedDriver();
        var factory = SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new NoopBinder(),
                new ScriptedDataSource(driver)
            ),
            catalog => catalog.Add<WidgetPersistence, Widget, string, WidgetSnapshot>()
        );

        return (driver, factory.OpenSession());
    }

    private static ref OpenReaderGuard Guard(ISession session) =>
        ref ((IQueryOrigin)session).Connection.Guard;

    private static async Task Refused(Action call) =>
        await Assert
            .That(call)
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Executing);

    private static async Task Refused<T>(Func<T> call) =>
        await Assert
            .That(() => _ = call())
            .Throws<InvalidOperationException>()
            .WithMessageContaining(Executing);

    /// <summary>Asserts that the asynchronous method threw from the call, before returning a task.</summary>
    private static async Task ThrowsFromCall<T>(Func<ValueTask<T>> call)
    {
        Exception? thrown = null;

        try
        {
            _ = call().AsTask();
        }
        catch (Exception exception)
        {
            thrown = exception;
        }

        await Assert.That(thrown).IsTypeOf<InvalidOperationException>();
        await Assert.That(thrown!.Message).Contains(Executing);
    }
}
