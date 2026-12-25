using System;
using System.Collections.Generic;
using System.Globalization;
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
            tickets.Select(JaTicketId.From),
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

    // A key of a short is one of few values, so these take ids of their own range on each run.
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyLinksOfShortKeysAreOneStatementEachWay(SessionApi api)
    {
        await EnsureSchemaAsync();

        var board = await SeedBoardAsync();
        var slots = Enumerable.Range(1, Many).Select(n => (short)n).ToArray();

        await ExecuteAsync(
            $"INSERT INTO ja_slots VALUES {Rows(slots, n => $"{n}")} ON CONFLICT DO NOTHING"
        );

        await WritesInOneStatement<JaBoard, Guid, JaSlot, short>(
            api,
            CreateArrayFactory,
            board,
            slots,
            static owner => owner.Slots,
            "ja_board_slots",
            $"board_id = '{board}'"
        );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyLinksOfDecimalKeysAreOneStatementEachWay(SessionApi api)
    {
        await EnsureSchemaAsync();

        var board = await SeedBoardAsync();
        var start = Random.Shared.NextInt64(1, long.MaxValue / 2);
        var prices = Enumerable.Range(1, Many).Select(n => start + n + 0.25m).ToArray();

        await ExecuteAsync(
            $"INSERT INTO ja_prices VALUES {Rows(prices, p => p.ToString(CultureInfo.InvariantCulture))}"
        );

        await WritesInOneStatement<JaBoard, Guid, JaPrice, decimal>(
            api,
            CreateArrayFactory,
            board,
            prices,
            static owner => owner.Prices,
            "ja_board_prices",
            $"board_id = '{board}'"
        );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyLinksOfDateKeysAreOneStatementEachWay(SessionApi api)
    {
        await EnsureSchemaAsync();

        var board = await SeedBoardAsync();
        var days = Enumerable
            .Range(1, Many)
            .Select(n => new DateOnly(2000, 1, 1).AddDays(n))
            .ToArray();

        await ExecuteAsync(
            $"INSERT INTO ja_days VALUES {Rows(days, d => $"'{d.ToString("O", CultureInfo.InvariantCulture)}'")} ON CONFLICT DO NOTHING"
        );

        await WritesInOneStatement<JaBoard, Guid, JaDay, DateOnly>(
            api,
            CreateArrayFactory,
            board,
            days,
            static owner => owner.Days,
            "ja_board_days",
            $"board_id = '{board}'"
        );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyLinksOfAKeyWithAFlagAreOneStatementEachWay(SessionApi api)
    {
        await EnsureSchemaAsync();

        var board = await SeedBoardAsync();
        var start = Random.Shared.Next(1, int.MaxValue / 2);

        var seats = Enumerable
            .Range(1, Many)
            .Select(n => new JaSeatKey(n % 2 == 0, start + n))
            .ToArray();

        await ExecuteAsync(
            $"INSERT INTO ja_seats VALUES {Rows(seats, s => $"{(s.Aisle ? "true" : "false")}, {s.Number}")}"
        );

        await WritesInOneStatement<JaBoard, Guid, JaSeat, JaSeatKey>(
            api,
            CreateArrayFactory,
            board,
            seats,
            static owner => owner.Seats,
            "ja_board_seats",
            $"board_id = '{board}'"
        );
    }

    // Two owners change two join tables, so the links of the tables alternate in write order: the
    // eight of the numbers go together and the three of the words do not.
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushGroupsOneJoinTableAndKeepsACommandPerLinkForAnother(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (first, second) = (await SeedBoardAsync(), await SeedBoardAsync());
        var firstNumbers = await SeedNumberLinksAsync(first, 5);
        var secondNumbers = await SeedNumberLinksAsync(second, 5);
        var firstWords = await SeedWordLinksAsync(first, 3);
        var secondWords = await SeedWordLinksAsync(second, 3);
        var log = new CommandLog();

        await using var source = ObservedDataSource.Open(database, "m2m-mixed", null, null, log);
        await using var session = CreateArrayFactory(source.DataSource).OpenSession();

        var one = (await session.Get<JaBoard, Guid>(api, first))!;
        var two = (await session.Get<JaBoard, Guid>(api, second))!;

        foreach (var owner in (JaBoard[])[one, two])
        {
            await session.Initialize(api, owner.Numbers);
            await session.Initialize(api, owner.Words);
        }

        RemoveAll(one.Numbers, n => firstNumbers.Take(4).Contains(n.Id));
        RemoveAll(two.Numbers, n => secondNumbers.Take(4).Contains(n.Id));
        RemoveAll(one.Words, w => firstWords.Take(2).Contains(w.Id));
        RemoveAll(two.Words, w => secondWords.Take(1).Contains(w.Id));

        await session.Flush(api);

        await Assert
            .That(Occurrences(log.Statements, "DELETE FROM \"ja_board_numbers\""))
            .IsEqualTo(1);

        await Assert.That(Occurrences(log.Statements, "USING unnest(")).IsEqualTo(1);

        await Assert
            .That(Occurrences(log.Statements, "DELETE FROM \"ja_board_words\""))
            .IsEqualTo(3);

        var boards = $"board_id IN ('{first}', '{second}')";

        await Assert
            .That(await RemainingAsync("ja_board_numbers", "number_id", boards))
            .IsEqualTo(Linked((first, firstNumbers[4]), (second, secondNumbers[4])));

        await Assert
            .That(await RemainingAsync("ja_board_words", "word_id", boards))
            .IsEqualTo(
                Linked((first, firstWords[2]), (second, secondWords[1]), (second, secondWords[2]))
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
        catalog.Add<JaDayPersistence, JaDay, DateOnly, JaDaySnapshot>();
        catalog.Add<JaPricePersistence, JaPrice, decimal, JaPriceSnapshot>();
        catalog.Add<JaSeatPersistence, JaSeat, JaSeatKey, JaSeatSnapshot>();
        catalog.Add<JaSlotPersistence, JaSlot, short, JaSlotSnapshot>();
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

    private async Task<string[]> SeedWordLinksAsync(Guid board, int count)
    {
        var words = Enumerable.Range(1, count).Select(_ => $"{Guid.NewGuid():N}").ToArray();

        await ExecuteAsync(
            $"""
            INSERT INTO ja_words VALUES {Rows(words, w => $"'{w}'")};
            INSERT INTO ja_board_words VALUES {Rows(words, w => $"'{board}', '{w}'")};
            """
        );

        return words;
    }

    private static void RemoveAll<T>(IList<T> links, Func<T, bool> removed)
    {
        foreach (var link in links.Where(removed).ToList())
        {
            links.Remove(link);
        }
    }

    private static string Linked<T>(params (Guid Board, T Target)[] links) =>
        string.Join(';', links.Select(l => $"{l.Board}:{l.Target}").Order(StringComparer.Ordinal));

    private async Task<string> RemainingAsync(string table, string target, string rows)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT board_id || ':' || {target} FROM {table} WHERE {rows}"
        );

        await using var reader = await command.ExecuteReaderAsync();

        var links = new List<string>();

        while (await reader.ReadAsync())
        {
            links.Add(reader.GetString(0));
        }

        return string.Join(';', links.Order(StringComparer.Ordinal));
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
