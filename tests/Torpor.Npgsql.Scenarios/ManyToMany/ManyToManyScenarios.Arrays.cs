using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Diagnostics;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Diagnostics;
using Torpor.Npgsql.Scenarios.ManyToMany.Arrays;
using Torpor.Npgsql.Scenarios.Observability;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.ManyToMany;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.ManyToMany;

/// <summary>
/// Live PostgreSQL scenarios for many join rows written by one statement (ADR-0035, Slice 5). Each
/// writes more links than either threshold.
/// </summary>
public abstract partial class ManyToManyScenarios
{
    private const int Many = 120;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyLinksOfLongKeysAreOneStatementEachWay(SessionApi api)
    {
        await EnsureSchemaAsync();

        var board = await SeedBoardAsync();
        var start = Random.Shared.NextInt64(1, long.MaxValue / 2);

        await ExecuteAsync(
            $"INSERT INTO ja_numbers SELECT {start} + n FROM generate_series(1, {Many}) n"
        );

        await WritesInOneStatement<JaBoard, Guid, JaNumber, long>(
            api,
            CreateArrayFactory,
            board,
            Enumerable.Range(1, Many).Select(n => start + n),
            static owner => owner.Numbers,
            "ja_board_numbers",
            $"board_id = '{board}'"
        );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyLinksOfConvertedKeysAreOneStatementEachWay(SessionApi api)
    {
        await EnsureSchemaAsync();

        var board = await SeedBoardAsync();
        var tickets = Guids(Many);

        await ExecuteAsync($"INSERT INTO ja_tickets VALUES {Rows(tickets, id => $"'{id}'")}");

        await WritesInOneStatement<JaBoard, Guid, JaTicket, JaTicketId>(
            api,
            CreateArrayFactory,
            board,
            tickets.Select(id => new JaTicketId(id)),
            static owner => owner.Tickets,
            "ja_board_tickets",
            $"board_id = '{board}'"
        );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyLinksOfStringKeysAreOneStatementEachWay(SessionApi api)
    {
        await EnsureSchemaAsync();

        var board = await SeedBoardAsync();
        var words = Guids(Many).Select(id => $"word {id}, \"quoted\"").ToArray();

        await ExecuteAsync($"INSERT INTO ja_words VALUES {Rows(words, word => $"'{word}'")}");

        await WritesInOneStatement<JaBoard, Guid, JaWord, string>(
            api,
            CreateArrayFactory,
            board,
            words,
            static owner => owner.Words,
            "ja_board_words",
            $"board_id = '{board}'"
        );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyLinksOfCompositeAndNativeEnumKeysAreOneStatementEachWay(SessionApi api)
    {
        await EnsureSchemaAsync();

        var number = Random.Shared.Next(1, int.MaxValue);
        var zone = $"zone-{number}";

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_routes VALUES ('South', {number});
            INSERT INTO m2m_stops SELECT '{zone}', n, 'stop' FROM generate_series(1, {Many}) n;
            """
        );

        await WritesInOneStatement<M2mRoute, M2mRouteKey, M2mStop, M2mStopKey>(
            api,
            CreateFactory,
            new M2mRouteKey(M2mRegion.South, number),
            Enumerable.Range(1, Many).Select(code => new M2mStopKey(zone, code)),
            static owner => owner.Stops,
            "m2m_route_stops",
            $"region = 'South' AND number = {number}"
        );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyLinksWithASharedColumnAreOneStatementEachWay(SessionApi api)
    {
        await EnsureSchemaAsync();

        var branch = Random.Shared.Next(3_000_000, int.MaxValue);

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_shelves VALUES ({branch}, 1);
            INSERT INTO m2m_books SELECT {branch}, n, 'book' FROM generate_series(1, {Many}) n;
            """
        );

        await WritesInOneStatement<M2mShelf, M2mShelfKey, M2mBook, M2mBookKey>(
            api,
            CreateFactory,
            new M2mShelfKey(branch, 1),
            Enumerable.Range(1, Many).Select(isbn => new M2mBookKey(branch, isbn)),
            static owner => owner.Books,
            "m2m_shelf_books",
            $"branch = {branch}"
        );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyLinksOfATenantCarryItsColumn(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (tenant, project) = (Guid.NewGuid(), Guid.NewGuid());
        var members = Guids(Many);

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_projects VALUES ('{project}', '{tenant}');
            INSERT INTO m2m_members VALUES {Rows(members, id => $"'{id}', '{tenant}', 'm'")};
            """
        );

        await WritesInOneStatement<M2mProject, Guid, M2mMember, Guid>(
            api,
            CreateTenantFactory,
            project,
            members,
            static owner => owner.Members,
            "m2m_project_members",
            $"project_id = '{project}' AND tenant_id = '{tenant}'",
            TenantIdentifier.From(tenant)
        );
    }

    // The flush writes a version guard, which returns the version, and the links: one result set
    // each, read in that order.
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteOfManyLinksReadsItsResultsBesideAReturningWrite(SessionApi api)
    {
        await EnsureSchemaAsync();

        var board = await SeedBoardAsync();
        var numbers = await SeedNumberLinksAsync(board, 8);

        await using var source = OpenSource();
        await using var session = CreateArrayFactory(source.DataSource).OpenSession();

        var owner = (await session.Get<JaBoard, Guid>(api, board))!;
        var before = owner.Version;

        await session.Initialize(api, owner.Numbers);

        owner.Numbers.Clear();

        await session.Flush(api);

        await Assert.That(owner.Version).IsNotEqualTo(before);
        await Assert
            .That(await LinksAsync("ja_board_numbers", $"board_id = '{board}'"))
            .IsEqualTo(0);
        await Assert.That(numbers.Length).IsEqualTo(8);

        // The version read back is the row's, so the next change is not stale.
        owner.Numbers.Add((await session.Get<JaNumber, long>(api, numbers[0]))!);

        await session.Flush(api);

        await Assert
            .That(await LinksAsync("ja_board_numbers", $"board_id = '{board}'"))
            .IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheOneCommandIsOneStatementEventAfterTheVersionGuard(SessionApi api)
    {
        await EnsureSchemaAsync();

        var board = await SeedBoardAsync();

        await SeedNumberLinksAsync(board, 8);

        var log = new StatementLogCapture();

        await using var source = OpenSource();

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(source.DataSource),
            AddBoards,
            TenantIsolation.None,
            new SessionDiagnostics { LoggerFactory = log }
        );

        await using var session = factory.OpenSession();

        var owner = (await session.Get<JaBoard, Guid>(api, board))!;

        await session.Initialize(api, owner.Numbers);

        var loads = log.Entries.Count;

        owner.Numbers.Clear();

        await session.Flush(api);

        var written = log.Entries.Skip(loads).ToList();

        await Assert.That(written.Count).IsEqualTo(2);

        await Assert
            .That((string)written[0].Fields["Statement"]!)
            .StartsWith("UPDATE \"ja_boards\"");

        await Assert.That((string)written[1].Fields["Statement"]!).Contains("USING unnest($1, $2)");

        await Assert.That(written[1].Fields["Rows"]).IsEqualTo(8);
        await Assert.That(written[1].Fields["Parameters"]).IsEqualTo("$1=?, $2=?");
    }

    public enum Mode
    {
        Autocommit,
        SessionTransaction,
        Supplied,
    }

    [Test]
    [MatrixDataSource]
    public async Task ALinkAlreadyGoneInTheMiddleKeepsNothingOfTheDelete(
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(Mode.Autocommit, Mode.SessionTransaction, Mode.Supplied)] Mode mode
    )
    {
        await EnsureSchemaAsync();

        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var tags = Guids(8);

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_courses VALUES ('{first}', 'a'), ('{second}', 'b');
            INSERT INTO m2m_tags VALUES {Rows(tags, id => $"'{id}', 't', 0")};
            INSERT INTO m2m_course_tags VALUES {Rows(tags, id => $"'{first}', '{id}'")};
            INSERT INTO m2m_course_tags VALUES {Rows(tags, id => $"'{second}', '{id}'")};
            """
        );

        await using var source = OpenSource();
        var factory = CreateFactory(source.DataSource);
        await using var connection = await source.DataSource.OpenConnectionAsync();
        await using var supplied =
            mode == Mode.Supplied ? await connection.BeginTransactionAsync() : null;

        await using var session = supplied is null
            ? factory.OpenSession()
            : factory.WithOptions().Connection(connection).Transaction(supplied).OpenSession();

        var one = (await session.Get<M2mCourse, Guid>(api, first))!;

        await session.Initialize(api, one.Tags);

        var two = (await session.Get<M2mCourse, Guid>(api, second))!;

        await session.Initialize(api, two.Tags);

        var gone = two.Tags[3].Id;

        await ExecuteAsync(
            $"DELETE FROM m2m_course_tags WHERE id = '{second}' AND tag_id = '{gone}'"
        );

        one.Tags.Clear();
        two.Tags.Clear();

        var transaction = mode == Mode.SessionTransaction ? await session.Begin(api) : null;

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.Identifier).IsEqualTo(second);

        if (transaction is not null)
        {
            await transaction.Rollback(api);
        }

        if (supplied is not null)
        {
            await supplied.RollbackAsync();
        }

        await Assert
            .That(await LinksAsync("m2m_course_tags", $"id IN ('{first}', '{second}')"))
            .IsEqualTo(15);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALinkThatExistsFailsTheInsertOfManyAndKeepsNone(SessionApi api)
    {
        await EnsureSchemaAsync();

        var course = Guid.NewGuid();
        var tags = Guids(Many);

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_courses VALUES ('{course}', 'a');
            INSERT INTO m2m_tags VALUES {Rows(tags, id => $"'{id}', 't', 0")};
            INSERT INTO m2m_course_tags VALUES ('{course}', '{tags[Many / 2]}');
            """
        );

        await using var source = OpenSource();
        await using var session = CreateFactory(source.DataSource).OpenSession();

        var owner = (await session.Get<M2mCourse, Guid>(api, course))!;

        foreach (var tag in tags)
        {
            owner.Tags.Add((await session.Get<M2mTag, Guid>(api, tag))!);
        }

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(failure!.SqlState).IsEqualTo(PostgresErrorCodes.UniqueViolation);
        await Assert.That(await LinksAsync("m2m_course_tags", $"id = '{course}'")).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADataSourceWithoutArraysStillWritesManyLinks(SessionApi api)
    {
        await EnsureSchemaAsync();

        var course = Guid.NewGuid();
        var tags = Guids(Many);
        var log = new CommandLog();

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_courses VALUES ('{course}', 'a');
            INSERT INTO m2m_tags VALUES {Rows(tags, id => $"'{id}', 't', 0")};
            """
        );

        var builder = new NpgsqlSlimDataSourceBuilder(database.ConnectionString);

        builder.UseLoggerFactory(log);

        await using var source = builder.Build();
        var factory = CreateFactory(source);

        await using (var session = factory.OpenSession())
        {
            var owner = (await session.Get<M2mCourse, Guid>(api, course))!;

            foreach (var tag in tags)
            {
                owner.Tags.Add((await session.Get<M2mTag, Guid>(api, tag))!);
            }

            // Inside the application's own transaction, which the question must not spoil.
            var transaction = await session.Begin(api);

            await session.Flush(api);
            await transaction.Commit(api);
        }

        await Assert.That(await LinksAsync("m2m_course_tags", $"id = '{course}'")).IsEqualTo(Many);

        await using (var session = factory.OpenSession())
        {
            var owner = (await session.Get<M2mCourse, Guid>(api, course))!;

            await session.Initialize(api, owner.Tags);

            owner.Tags.Clear();

            await session.Flush(api);
        }

        await Assert.That(await LinksAsync("m2m_course_tags", $"id = '{course}'")).IsEqualTo(0);
        await Assert.That(log.Statements).DoesNotContain("unnest");

        await Assert
            .That(Occurrences(log.Statements, "DELETE FROM \"m2m_course_tags\""))
            .IsEqualTo(Many);
    }

    // Links every target to an owner that has none, then removes them all, and expects one
    // statement for each.
    private async Task WritesInOneStatement<TOwner, TOwnerId, TTarget, TTargetId>(
        SessionApi api,
        Func<NpgsqlDataSource, SessionFactory> createFactory,
        TOwnerId ownerId,
        IEnumerable<TTargetId> targetIds,
        Func<TOwner, IList<TTarget>> links,
        string table,
        string ownerRows,
        TenantIdentifier? tenant = null
    )
        where TOwner : class
        where TOwnerId : notnull, IEquatable<TOwnerId>
        where TTarget : class
        where TTargetId : notnull, IEquatable<TTargetId>
    {
        var log = new CommandLog();

        await using var source = ObservedDataSource.Open(database, "m2m-arrays", null, null, log);
        var factory = createFactory(source.DataSource);

        ISession Open() => tenant is { } scope ? factory.OpenSession(scope) : factory.OpenSession();

        await using (var session = Open())
        {
            var owner = (await session.Get<TOwner, TOwnerId>(api, ownerId))!;

            foreach (var targetId in targetIds)
            {
                links(owner).Add((await session.Get<TTarget, TTargetId>(api, targetId))!);
            }

            await session.Flush(api);
        }

        await Assert.That(await LinksAsync(table, ownerRows)).IsEqualTo(Many);
        await Assert.That(Occurrences(log.Statements, $"INSERT INTO \"{table}\"")).IsEqualTo(1);

        await using (var session = Open())
        {
            var owner = (await session.Get<TOwner, TOwnerId>(api, ownerId))!;

            await session.Initialize(api, links(owner));

            await Assert.That(links(owner).Count).IsEqualTo(Many);

            links(owner).Clear();

            await session.Flush(api);
        }

        await Assert.That(await LinksAsync(table, ownerRows)).IsEqualTo(0);
        await Assert.That(Occurrences(log.Statements, $"DELETE FROM \"{table}\"")).IsEqualTo(1);
        await Assert.That(Occurrences(log.Statements, "FROM unnest(")).IsEqualTo(1);
        await Assert.That(Occurrences(log.Statements, "USING unnest(")).IsEqualTo(1);
    }

    private static SessionFactory CreateArrayFactory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), AddBoards);

    private static void AddBoards(MappingCatalog catalog)
    {
        catalog.Add<JaBoardPersistence, JaBoard, Guid, JaBoardSnapshot>();
        catalog.Add<JaNumberPersistence, JaNumber, long, JaNumberSnapshot>();
        catalog.Add<JaTicketPersistence, JaTicket, JaTicketId, JaTicketSnapshot>();
        catalog.Add<JaWordPersistence, JaWord, string, JaWordSnapshot>();
    }

    private async Task<Guid> SeedBoardAsync()
    {
        var board = Guid.NewGuid();

        await ExecuteAsync($"INSERT INTO ja_boards VALUES ('{board}')");

        return board;
    }

    private async Task<long[]> SeedNumberLinksAsync(Guid board, int count)
    {
        var start = Random.Shared.NextInt64(1, long.MaxValue / 2);
        var numbers = Enumerable.Range(1, count).Select(n => start + n).ToArray();

        await ExecuteAsync(
            $"""
            INSERT INTO ja_numbers VALUES {Rows(numbers, n => $"{n}")};
            INSERT INTO ja_board_numbers VALUES {Rows(numbers, n => $"'{board}', {n}")};
            """
        );

        return numbers;
    }

    private async Task<int> LinksAsync(string table, string rows)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT count(*) FROM {table} WHERE {rows}"
        );

        return (int)(long)(await command.ExecuteScalarAsync())!;
    }

    private static Guid[] Guids(int count) =>
        [.. Enumerable.Range(0, count).Select(_ => Guid.NewGuid())];

    private static string Rows<T>(IEnumerable<T> values, Func<T, string> row) =>
        string.Join(", ", values.Select(value => $"({row(value)})"));

    private static int Occurrences(string text, string part) => text.Split(part).Length - 1;
}
