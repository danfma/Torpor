using System;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions.Queries;

public sealed class CriteriaSessionTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CountWidensInt32ProviderResults(bool asynchronous)
    {
        var (driver, session) = Open();
        using var owned = session;
        session.FlushMode = FlushMode.Manual;
        driver.Rows = 1;
        driver.Scalar = 7;
        var query = session.Query<Widget>();

        await Assert.That(asynchronous ? await query.CountAsync() : query.Count()).IsEqualTo(7L);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    public async Task CommandCreationIsGuardedBeforeAProviderCanReenter()
    {
        var (driver, session) = Open();
        using var owned = session;
        session.FlushMode = FlushMode.Manual;
        var connection = ((IQueryOrigin)session).Connection;

        driver.BeforeCommandCreation = () =>
        {
            try
            {
                connection.Guard.ThrowIfReading();
            }
            catch (InvalidOperationException)
            {
                return;
            }

            connection.Guard.Enter();
        };

        try
        {
            await Assert.That(session.Query<Widget>().List().Count).IsEqualTo(0);
            await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
            connection.Guard.ThrowIfReading();
        }
        finally
        {
            connection.Guard.Exit();
        }
    }

    [Test]
    [Arguments(false, "execute")]
    [Arguments(true, "execute")]
    [Arguments(false, "read")]
    [Arguments(true, "read")]
    [Arguments(false, "close")]
    [Arguments(true, "close")]
    public async Task DriverFailuresDisposeOnceReleaseGuardAndKeepReusableQueries(
        bool asynchronous,
        string failure
    )
    {
        var (driver, session) = Open();
        using var owned = session;
        session.FlushMode = FlushMode.Manual;
        driver.FailsExecute = failure == "execute";
        driver.FailsReadAt = failure == "read" ? 0 : -1;
        driver.FailsClose = failure == "close";
        var query = session.Query<Widget>();

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await query.ListAsync();
                }
                else
                {
                    query.List();
                }
            })
            .Throws<InvalidOperationException>()
            .WithMessage($"Injected {failure} failure.");

        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
        driver.FailsExecute = false;
        driver.FailsReadAt = -1;
        driver.FailsClose = false;

        await Assert
            .That(asynchronous ? (await query.ListAsync()).Count : query.List().Count)
            .IsEqualTo(0);

        await Assert.That(driver.CommandsDisposed).IsEqualTo(2);
    }

    [Test]
    public async Task ReusableTerminalsCreateFreshListsAndDisposeFreshCommands()
    {
        var (driver, session) = Open();
        using var owned = session;
        session.FlushMode = FlushMode.Manual;
        var query = session.Query<Widget>();
        await Assert.That(driver.ConnectionsCreated).IsEqualTo(1); // Factory capability probe only.
        var first = query.List();
        var second = await query.ListAsync();
        await Assert.That(first).IsNotSameReferenceAs(second);
        await Assert.That(query.UniqueResult()).IsNull();
        await Assert.That(await query.UniqueResultAsync()).IsNull();
        await Assert.That(driver.CommandsDisposed).IsEqualTo(4);
    }

    [Test]
    public async Task PreCancelledQueryCreatesNoCommandAndRemainsReusable()
    {
        var (driver, session) = Open();
        using var owned = session;
        var query = session.Query<Widget>();
        var cancelled = new CancellationToken(true);

        await Assert
            .That(async () => await query.ListAsync(cancelled))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await query.UniqueResultAsync(cancelled))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await query.CountAsync(cancelled))
            .Throws<OperationCanceledException>();

        await Assert.That(driver.ConnectionsCreated).IsEqualTo(1); // Factory capability probe only.
        await Assert.That(driver.CommandsDisposed).IsEqualTo(0);
        await Assert.That(query.List().Count).IsEqualTo(0);
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    public async Task TerminalsRecheckDisposedSessionAndGuardBeforeBinding()
    {
        var (driver, session) = Open();
        var query = session.Query<Widget>();
        ((IQueryOrigin)session).Connection.Guard.Enter();
        await Assert.That(() => query.List()).Throws<InvalidOperationException>();

        await Assert
            .That(() =>
            {
                _ = query.CountAsync().AsTask();
            })
            .Throws<InvalidOperationException>();

        await Assert.That(driver.CommandsDisposed).IsEqualTo(0);
        ((IQueryOrigin)session).Connection.Guard.Exit();
        session.Dispose();

        await Assert
            .That(() =>
            {
                _ = query.ListAsync().AsTask();
            })
            .Throws<ObjectDisposedException>();

        await Assert.That(() => query.Count()).Throws<ObjectDisposedException>();
        await Assert.That(() => session.Query<Widget>()).Throws<ObjectDisposedException>();
    }

    [Test]
    public async Task QueryRejectsUnmappedEntityBeforeIo()
    {
        var (driver, session) = Open();
        using var owned = session;
        await Assert.That(() => session.Query<object>()).Throws<InvalidOperationException>();
        await Assert.That(driver.ConnectionsCreated).IsEqualTo(1); // Factory capability probe only.
    }

    [Test]
    public async Task ReentrantBindingIsRejectedBeforeAnotherCommandExecutes()
    {
        var (driver, session) = Open();
        using var owned = session;
        session.FlushMode = FlushMode.Manual;

        var column = Column<Widget, string>.Generated(
            WidgetPersistence.Shape,
            0,
            "C0",
            (_, _) => session.Query<Widget>().List(),
            static (reader, ordinal) => reader.GetString(ordinal)
        );

        var query = session.Query<Widget>().Where(column.Eq("A"));
        await Assert.That(() => query.List()).Throws<InvalidOperationException>();
        await Assert.That(driver.Events).IsEqualTo("");
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
    }

    [Test]
    public async Task CountAsyncThrowsSynchronouslyOnParameterBindingFailure()
    {
        var (driver, session) = Open();
        using var owned = session;
        session.FlushMode = FlushMode.Manual;

        var column = Column<Widget, string>.Generated(
            WidgetPersistence.Shape,
            0,
            "C0",
            (_, _) => throw new FormatException("Converter rejected parameter."),
            static (reader, ordinal) => reader.GetString(ordinal)
        );

        var query = session.Query<Widget>().Where(column.Eq("A"));

        await Assert
            .That(() =>
            {
                _ = query.CountAsync().AsTask();
            })
            .Throws<FormatException>();
        await Assert.That(driver.Events).IsEqualTo("");
        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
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
}
