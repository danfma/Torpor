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

/// <summary>Live PostgreSQL scenarios for a statement of many join rows that fails, or cannot be used.</summary>
public abstract partial class ManyToManyScenarios
{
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
        var tags = Guids(30);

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
            .IsEqualTo(59);
    }

    // Two join tables of two owners, each with a link already gone: the numbers of the second
    // board and the words of the first, which comes first in write order.
    [Test]
    [MatrixDataSource]
    public async Task LinksGoneInTwoJoinTablesNameAStaleOwnerAndKeepNothing(
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(3, 8)] int links
    )
    {
        await EnsureSchemaAsync();

        var (first, second) = (await SeedBoardAsync(), await SeedBoardAsync());

        await SeedNumberLinksAsync(first, links);

        var numbers = await SeedNumberLinksAsync(second, links);
        var words = await SeedWordLinksAsync(first, links);

        await SeedWordLinksAsync(second, links);

        await using var source = OpenSource();
        await using var session = CreateArrayFactory(source.DataSource).OpenSession();

        foreach (var board in new[] { first, second })
        {
            var owner = (await session.Get<JaBoard, Guid>(api, board))!;

            await session.Initialize(api, owner.Numbers);
            await session.Initialize(api, owner.Words);

            owner.Numbers.Clear();
            owner.Words.Clear();
        }

        await ExecuteAsync(
            $"""
            DELETE FROM ja_board_numbers WHERE board_id = '{second}' AND number_id = {numbers[1]};
            DELETE FROM ja_board_words WHERE board_id = '{first}' AND word_id = '{words[1]}';
            """
        );

        var failure = await Assert
            .That(async () => await session.Flush(api))
            .Throws<StaleObjectStateException>();

        // Below the threshold each link keeps its command, and the first in write order is named.
        // With one command a table, either stale owner may be (ADR-0035, Slice 5).
        if (links < 7)
        {
            await Assert.That(failure!.Identifier).IsEqualTo(first);
        }
        else
        {
            await Assert.That(new object[] { first, second }).Contains(failure!.Identifier!);
        }

        var boards = $"board_id IN ('{first}', '{second}')";

        await Assert.That(await LinksAsync("ja_board_numbers", boards)).IsEqualTo((2 * links) - 1);

        await Assert.That(await LinksAsync("ja_board_words", boards)).IsEqualTo((2 * links) - 1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASuppliedConnectionIsAskedOnlyForManyLinksAndThenRemembers(SessionApi api)
    {
        await EnsureSchemaAsync();

        var log = new CommandLog();
        var builder = new NpgsqlDataSourceBuilder(database.ConnectionString);

        builder.UseLoggerFactory(log);

        await using var source = builder.Build();
        var factory = CreateArrayFactory(source);
        await using var connection = await source.OpenConnectionAsync();

        await ClearNumbersAsync(8);

        await Assert.That(log.Statements).DoesNotContain("unnest");

        await ClearNumbersAsync(50);

        await Assert.That(Occurrences(log.Statements, "USING unnest")).IsEqualTo(1);

        await ClearNumbersAsync(8);

        await Assert.That(Occurrences(log.Statements, "USING unnest")).IsEqualTo(2);

        async Task ClearNumbersAsync(int links)
        {
            var board = await SeedBoardAsync();

            await SeedNumberLinksAsync(board, links);

            await using var transaction = await connection.BeginTransactionAsync();

            await using var session = factory
                .WithOptions()
                .Connection(connection)
                .Transaction(transaction)
                .OpenSession();

            var owner = (await session.Get<JaBoard, Guid>(api, board))!;

            await session.Initialize(api, owner.Numbers);

            owner.Numbers.Clear();

            await session.Flush(api);
            await transaction.CommitAsync();

            await Assert
                .That(await LinksAsync("ja_board_numbers", $"board_id = '{board}'"))
                .IsEqualTo(0);
        }
    }

    // The root and the subtype load the same join table: their links are one group.
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LinksOwnedAcrossAHierarchyAreOneStatement(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (asset, laptop) = (Guid.NewGuid(), Guid.NewGuid());
        var tags = Guids(4);
        var log = new CommandLog();

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_assets VALUES ('{asset}', 'asset'), ('{laptop}', 'laptop');
            INSERT INTO m2m_tags VALUES {Rows(tags, id => $"'{id}', 't', 0")};
            INSERT INTO m2m_asset_tags VALUES {Rows(tags, id => $"'{asset}', '{id}'")};
            INSERT INTO m2m_asset_tags VALUES {Rows(tags, id => $"'{laptop}', '{id}'")};
            """
        );

        var builder = new NpgsqlDataSourceBuilder(database.ConnectionString);

        builder.UseLoggerFactory(log);

        await using var source = builder.Build();
        await using var session = CreateWriteFactory(source).OpenSession();

        var root = (await session.Get<M2mAsset, Guid>(api, asset))!;
        var subtype = (await session.Get<M2mLaptop, Guid>(api, laptop))!;

        await session.Initialize(api, root.Tags);
        await session.Initialize(api, subtype.Tags);

        root.Tags.Clear();
        subtype.Tags.Clear();

        await session.Flush(api);

        await Assert
            .That(await LinksAsync("m2m_asset_tags", $"asset_id IN ('{asset}', '{laptop}')"))
            .IsEqualTo(0);

        await Assert.That(Occurrences(log.Statements, "USING unnest")).IsEqualTo(1);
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
}
