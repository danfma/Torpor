using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.MultiTenancy;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Modules;
using Torpor.Npgsql.Scenarios.Topics;
using Torpor.Sessions;
using Torpor.Testing.Publishing.Modules;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Tenancy.Routing;

/// <summary>
/// The checkout and reset lifecycle of a schema route's pool (ADR-0013, Decision 3) on real
/// PostgreSQL: the tenant search path is in force before the first statement of every kind, also on
/// a pooled backend an earlier session left with another search path, and a schema the server
/// would silently ignore is refused. The same scenarios run under JIT and Native AOT.
/// </summary>
public abstract class SchemaRouteScenarios(ScenarioDatabase database)
{
    private const string PublicDecoy = "public decoy";

    /// <summary>How an earlier session leaves its pooled backend with a foreign search path.</summary>
    public enum Leaving
    {
        AfterAutocommit,
        AfterCommit,
        AfterRollback,
        AfterCancellation,
        DisposedInTransaction,
    }

    /// <summary>The first statement the next session sends on the reused backend.</summary>
    private enum FirstUse
    {
        AutocommitScalar,
        TransactionScalar,
        Reader,
        SingleWrite,
        BatchedWrite,
    }

    [Test]
    [Arguments(SessionApi.Sync, Leaving.AfterAutocommit)]
    [Arguments(SessionApi.Async, Leaving.AfterAutocommit)]
    [Arguments(SessionApi.Sync, Leaving.AfterCommit)]
    [Arguments(SessionApi.Async, Leaving.AfterCommit)]
    [Arguments(SessionApi.Sync, Leaving.AfterRollback)]
    [Arguments(SessionApi.Async, Leaving.AfterRollback)]
    [Arguments(SessionApi.Sync, Leaving.AfterCancellation)]
    [Arguments(SessionApi.Async, Leaving.AfterCancellation)]
    [Arguments(SessionApi.Sync, Leaving.DisposedInTransaction)]
    [Arguments(SessionApi.Async, Leaving.DisposedInTransaction)]
    public async Task PooledSchemaStateIsReset(SessionApi api, Leaving leaving)
    {
        await using var route = await SingleBackendRouteAsync();
        var factory = Factory(route);
        var schema = SchemaOf(route);

        foreach (var firstUse in Enum.GetValues<FirstUse>())
        {
            var dirtied = await LeaveWithPublicSearchPathAsync(factory, route, api, leaving);

            await using var session = factory.OpenSession(route.Tenant);

            await ProveTenantSchemaAsync(session, route, schema, api, firstUse);

            // The proof ran on the very backend the earlier session changed, not on a fresh one.
            await Assert.That(await BackendAsync(session, api)).IsEqualTo(dirtied);
        }

        await Assert.That(await route.Backends.CountAsync()).IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OpeningIsLazyAndTheSchemaHoldsAcrossTransactions(SessionApi api)
    {
        await using var route = await SingleBackendRouteAsync();
        var schema = SchemaOf(route);
        var session = Factory(route).OpenSession(route.Tenant);

        await Assert.That(await route.Backends.CountAsync()).IsEqualTo(0L);

        var first = await session.Begin(api);
        var backend = await BackendAsync(session, api);

        await Assert.That(await SearchPathAsync(session, api)).IsEqualTo(schema.SearchPath);
        await session.CreateSQLQuery($"SET LOCAL search_path TO public").ExecuteUpdate(api);
        await Assert.That(await SearchPathAsync(session, api)).IsEqualTo("public");
        await first.Commit(api);

        // SET LOCAL ended with its transaction: autocommit and the next transaction are the tenant's.
        await Assert.That(await SearchPathAsync(session, api)).IsEqualTo(schema.SearchPath);

        var second = await session.Begin(api);

        await Assert.That(await SearchPathAsync(session, api)).IsEqualTo(schema.SearchPath);
        await Assert.That(await BackendAsync(session, api)).IsEqualTo(backend);
        await second.Rollback(api);
        await session.Close(api);

        await Assert.That(Occurrences(route.Statements, "has_schema_privilege")).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SchemaIsVerifiedOncePerRouteNotPerConnection(SessionApi api)
    {
        await using var route = await TenantRoute.InSchemaAsync(database, UniqueSchema());
        var factory = Factory(route);

        // Three sessions held open together need three physical connections.
        await using var one = factory.OpenSession(route.Tenant);
        await using var two = factory.OpenSession(route.Tenant);
        await using var three = factory.OpenSession(route.Tenant);

        var backends = new[]
        {
            await BackendAsync(one, api),
            await BackendAsync(two, api),
            await BackendAsync(three, api),
        };

        await Assert.That(backends).HasDistinctItems();
        await Assert.That(Occurrences(route.Statements, "has_schema_privilege")).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task MissingSchemaIsRefusedWithoutPublicFallback(SessionApi api)
    {
        var schema = UniqueSchema();
        var code = $"missing-{Guid.NewGuid():N}";

        await SeedPublicDecoyAsync(code);

        await using var route = TenantRoute.OverSchema(
            database,
            schema,
            $"DROP SCHEMA IF EXISTS {schema.Quoted} CASCADE"
        );

        var factory = Factory(route);

        await using (var refused = factory.OpenSession(route.Tenant))
        {
            var failure = await Assert
                .That(async () => await refused.Get<Topic, string>(api, code))
                .Throws<Exception>();

            await Assert.That(Describe(failure!)).Contains("does not exist");
        }

        // The refusal is not remembered: once the operator creates the schema, the route works.
        await route.ExecuteAsync(
            $"CREATE SCHEMA {schema.Quoted}; "
                + $"CREATE TABLE {schema.Quoted}.topics (code text PRIMARY KEY, title text NOT NULL)"
        );

        await route.SeedTopicAsync(code, "tenant");

        await using var session = factory.OpenSession(route.Tenant);

        await Assert.That((await session.Get<Topic, string>(api, code))!.Title).IsEqualTo("tenant");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InaccessibleSchemaIsRefusedWithoutPublicFallback(SessionApi api)
    {
        var code = $"inaccessible-{Guid.NewGuid():N}";

        await SeedPublicDecoyAsync(code);

        // A role of this scenario alone, with no grant at all: LoginRole grants on the shared orders
        // table, and two concurrent GRANTs on one table fail with "tuple concurrently updated".
        var role = $"torpor_{Guid.NewGuid():N}";
        var password = Guid.NewGuid().ToString("N");

        // Without an explicit database the server would look for one named after the new role.
        var current = await CurrentDatabaseAsync();

        // The schema and its tables exist, but the route's role was never granted USAGE on it.
        await using var route = await TenantRoute.InSchemaAsync(
            database,
            UniqueSchema(),
            settings =>
            {
                settings.Username = role;
                settings.Password = password;
                settings.Database = current;
            }
        );

        await route.ExecuteAsync($"CREATE ROLE {role} LOGIN PASSWORD '{password}'");

        try
        {
            await route.SeedTopicAsync(code, "tenant");

            var session = Factory(route).OpenSession(route.Tenant);

            var failure = await Assert
                .That(async () => await session.Get<Topic, string>(api, code))
                .Throws<Exception>();

            await Assert.That(Describe(failure!)).Contains("USAGE");
            await session.Close(api);
        }
        finally
        {
            await route.Pool.DisposeAsync();
            await route.ExecuteAsync($"DROP ROLE {role}");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATerminatedPooledBackendIsRetiredNotReusedDirty(SessionApi api)
    {
        await using var route = await SingleBackendRouteAsync();
        var factory = Factory(route);
        var schema = SchemaOf(route);

        var dirtied = await LeaveWithPublicSearchPathAsync(
            factory,
            route,
            api,
            Leaving.AfterAutocommit
        );

        // The reset Npgsql owes this idle backend can no longer run.
        await route.Backends.TerminateAsync();

        await using (var broken = factory.OpenSession(route.Tenant))
        {
            // Whether the driver notices on checkout or fails the first statement, nothing may
            // run on the dirty backend with the foreign search path.
            var observed = await SearchPathOrFailureAsync(broken, api);

            await Assert.That(observed ?? schema.SearchPath).IsEqualTo(schema.SearchPath);
        }

        await using var session = factory.OpenSession(route.Tenant);

        await Assert.That(await SearchPathAsync(session, api)).IsEqualTo(schema.SearchPath);
        await Assert.That(await BackendAsync(session, api)).IsNotEqualTo(dirtied);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AWriteFailureSurvivesTheResetOfItsConnection(SessionApi api)
    {
        await using var route = await SingleBackendRouteAsync();
        var factory = Factory(route);
        var schema = SchemaOf(route);
        var code = $"duplicate-{Guid.NewGuid():N}";

        await route.SeedTopicAsync(code, "first");

        var session = factory.OpenSession(route.Tenant);
        var dirtied = await BackendAsync(session, api);

        session.Add(new Topic(code, "second"));

        var failure = await Assert.That(async () => await session.Flush(api)).Throws<Exception>();

        // The original failure, a unique violation of the tenant's own table, reaches the caller;
        // changing the search path afterwards and releasing the connection does not replace it.
        await Assert.That(SqlStateOf(failure!)).IsEqualTo(PostgresErrorCodes.UniqueViolation);

        // The refused insert stays pending; keep the native statement from flushing it again.
        session.FlushMode = FlushMode.Manual;
        await session.CreateSQLQuery($"SET search_path TO public").ExecuteUpdate(api);
        await session.Close(api);

        await using var next = factory.OpenSession(route.Tenant);

        await Assert.That(await SearchPathAsync(next, api)).IsEqualTo(schema.SearchPath);
        await Assert.That(await BackendAsync(next, api)).IsEqualTo(dirtied);
        await Assert.That(await route.TopicTitleAsync(code)).IsEqualTo("first");
    }

    // Pins today's behaviour (ADR-0002, "Amendment: schema-qualified tables"); whether routing
    // should refuse it is open.
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASchemaQualifiedTableIsSharedByEveryTenantRoute(SessionApi api)
    {
        await using var tenants = await RoutedTenants.CreateAsync(database, RouteKind.Schema);

        var factory = RoutedCatalog.Factory(
            tenants.Template,
            static catalog =>
            {
                catalog.Add<
                    CourseEnrollmentPersistence,
                    CourseEnrollment,
                    Guid,
                    CourseEnrollmentSnapshot
                >();

                catalog.Add<
                    BilledEnrollmentPersistence,
                    BilledEnrollment,
                    Guid,
                    BilledEnrollmentSnapshot
                >();
            },
            KeyValuePair.Create(tenants.A.Tenant, tenants.A.Provider),
            KeyValuePair.Create(tenants.B.Tenant, tenants.B.Provider)
        );

        var course = new CourseEnrollment(Guid.NewGuid(), "Shared");

        await using (var writer = factory.OpenSession(tenants.A.Tenant))
        {
            writer.Add(course);

            var transaction = await writer.Begin(api);

            await writer.Flush(api);
            await transaction.Commit(api);
        }

        await using var reader = factory.OpenSession(tenants.B.Tenant);
        var found = await reader.Get<CourseEnrollment, Guid>(api, course.Id);

        await Assert.That(found).IsNotNull();
        await Assert.That(found!.Student).IsEqualTo("Shared");
    }

    /// <summary>
    /// Runs a session that sets the session-level search path to <c>public</c> through trusted
    /// native SQL and ends as <paramref name="leaving"/> says, returning its connection to the pool.
    /// </summary>
    /// <returns>The backend the session ran on.</returns>
    private static async Task<int> LeaveWithPublicSearchPathAsync(
        SessionFactory factory,
        TenantRoute route,
        SessionApi api,
        Leaving leaving
    )
    {
        var session = factory.OpenSession(route.Tenant);
        var backend = await BackendAsync(session, api);

        await session.CreateSQLQuery($"SET search_path TO public").ExecuteUpdate(api);
        await Assert.That(await SearchPathAsync(session, api)).IsEqualTo("public");

        switch (leaving)
        {
            case Leaving.AfterCommit:
                var committed = await session.Begin(api);

                await session
                    .CreateSQLQuery($"SET search_path TO public, pg_temp")
                    .ExecuteUpdate(api);

                await committed.Commit(api);
                break;
            case Leaving.AfterRollback:
                var rolledBack = await session.Begin(api);

                await session.CreateSQLQuery($"SELECT 1").UniqueResult<int>(api);
                await rolledBack.Rollback(api);
                break;
            case Leaving.AfterCancellation:
                await CancelAStatementAsync(session, route);
                break;
            case Leaving.DisposedInTransaction:
                await session.Begin(api);
                await session.CreateSQLQuery($"SELECT 1").UniqueResult<int>(api);
                break;
        }

        await session.Close(api);

        return backend;
    }

    private static async Task CancelAStatementAsync(ISession session, TenantRoute route)
    {
        using var cancellation = new CancellationTokenSource();

        var sleeping = session
            .CreateSQLQuery($"SELECT pg_sleep(30)")
            .ListAsync<string>(cancellation.Token)
            .AsTask();

        await route.Backends.WaitUntilRunningAsync("SELECT pg_sleep");
        await cancellation.CancelAsync();

        await Assert.That(async () => await sleeping).Throws<OperationCanceledException>();
    }

    /// <summary>Sends <paramref name="firstUse"/> as the session's first statement and proves where it ran.</summary>
    private async Task ProveTenantSchemaAsync(
        ISession session,
        TenantRoute route,
        PostgreSqlSchemaName schema,
        SessionApi api,
        FirstUse firstUse
    )
    {
        var code = $"{firstUse}-{Guid.NewGuid():N}";

        switch (firstUse)
        {
            case FirstUse.AutocommitScalar:
                await Assert.That(await SearchPathAsync(session, api)).IsEqualTo(schema.SearchPath);
                break;
            case FirstUse.TransactionScalar:
                var transaction = await session.Begin(api);

                await Assert.That(await SearchPathAsync(session, api)).IsEqualTo(schema.SearchPath);
                await transaction.Commit(api);
                break;
            case FirstUse.Reader:
                await SeedPublicDecoyAsync(code);
                await route.SeedTopicAsync(code, "tenant");

                var topic = await session.Get<Topic, string>(api, code);

                await Assert.That(topic!.Title).IsEqualTo("tenant");
                break;
            case FirstUse.SingleWrite:
                session.Add(new Topic(code, "written"));
                await session.Flush(api);

                await Assert.That(await route.TopicTitleAsync(code)).IsEqualTo("written");
                await Assert.That(await PublicTopicAsync(code)).IsNull();
                break;
            case FirstUse.BatchedWrite:
                session.Add(new Topic(code, "batched"));
                session.Add(new Topic($"{code}-2", "batched"));
                await session.Flush(api);

                await Assert.That(await route.TopicTitleAsync(code)).IsEqualTo("batched");
                await Assert.That(await route.TopicTitleAsync($"{code}-2")).IsEqualTo("batched");
                await Assert.That(await PublicTopicAsync(code)).IsNull();
                await Assert.That(route.Statements).Contains("BATCH");
                break;
        }
    }

    private SessionFactory Factory(TenantRoute route) =>
        RoutedCatalog.Factory(NpgsqlProvider.Create(database.DataSource), route);

    /// <summary>A schema route whose pool holds one connection, so every session reuses one backend.</summary>
    private Task<TenantRoute> SingleBackendRouteAsync() =>
        TenantRoute.InSchemaAsync(database, UniqueSchema(), settings => settings.MaxPoolSize = 1);

    private async Task<string> CurrentDatabaseAsync()
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT pg_catalog.current_database()::text"
        );

        return (string)(await command.ExecuteScalarAsync())!;
    }

    private async Task SeedPublicDecoyAsync(string code)
    {
        await using var command = database.DataSource.CreateCommand(
            "INSERT INTO public.topics (code, title) VALUES ($1, $2)"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = code });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = PublicDecoy });

        await command.ExecuteNonQueryAsync();
    }

    private async Task<string?> PublicTopicAsync(string code)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT title FROM public.topics WHERE code = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = code });

        return (string?)await command.ExecuteScalarAsync();
    }

    private static PostgreSqlSchemaName UniqueSchema() =>
        PostgreSqlSchemaName.From($"tenant_{Guid.NewGuid():N}");

    private static PostgreSqlSchemaName SchemaOf(TenantRoute route) =>
        PostgreSqlSchemaName.From(
            new NpgsqlConnectionStringBuilder(route.Pool.ConnectionString).SearchPath!.Split('"')[1]
        );

    private static async Task<string> SearchPathAsync(ISession session, SessionApi api) =>
        (
            await session
                .CreateSQLQuery($"SELECT pg_catalog.current_setting('search_path')")
                .UniqueResult<string>(api)
        )!;

    private static async Task<string?> SearchPathOrFailureAsync(ISession session, SessionApi api)
    {
        try
        {
            return await SearchPathAsync(session, api);
        }
        catch (Exception failure) when (failure is NpgsqlException or InvalidOperationException)
        {
            return null;
        }
    }

    private static async Task<int> BackendAsync(ISession session, SessionApi api) =>
        await session.CreateSQLQuery($"SELECT pg_catalog.pg_backend_pid()").UniqueResult<int>(api);

    private static int Occurrences(string statements, string fragment) =>
        statements.Split(fragment).Length - 1;

    private static string Describe(Exception failure) =>
        failure.InnerException is { } inner
            ? $"{failure.Message} <- {Describe(inner)}"
            : failure.Message;

    private static string? SqlStateOf(Exception failure) =>
        failure switch
        {
            PostgresException postgres => postgres.SqlState,
            { InnerException: { } inner } => SqlStateOf(inner),
            _ => null,
        };
}
