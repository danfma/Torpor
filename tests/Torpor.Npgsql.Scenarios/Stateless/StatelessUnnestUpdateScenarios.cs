using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Torpor.Diagnostics;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Stateless;

/// <summary>
/// Real PostgreSQL 18 scenarios (inherited by both JIT and Native AOT test suites) exercising
/// single-statement <c>IStatelessSession.UpdateMultiple</c> via <c>UPDATE ... FROM unnest(...)</c>
/// over <see cref="NpgsqlSlimDataSourceBuilder"/> with <c>EnableArrays()</c>, plus automatic
/// fallback to <c>NpgsqlBatch</c> without <c>EnableArrays()</c> and for <c>byte</c>/<c>sbyte</c>.
/// </summary>
public abstract class StatelessUnnestUpdateScenarios(ScenarioDatabase database)
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CounterAndNullableCounterUpdatesAdvanceVersionsAndRollBackOnConflict(
        SessionApi api
    )
    {
        await using var schema = await UnnestSchema.CreateAsync(
            database,
            """
            CREATE TABLE unnest_counter_rows (
                id uuid PRIMARY KEY,
                notes text NULL,
                version integer NOT NULL
            );
            CREATE TABLE unnest_nullable_counter_rows (
                id uuid PRIMARY KEY,
                notes text NULL,
                version bigint NULL
            );
            """
        );
        await using var dataSource = schema.OpenSlimWithArrays();
        var factory = CounterFactory(dataSource);

        var rows = Enumerable
            .Range(0, 5)
            .Select(i => new UnnestCounterRow(Guid.NewGuid(), $"init-{i}", 0))
            .ToList();

        var nullableRows = Enumerable
            .Range(0, 3)
            .Select(i => new UnnestNullableCounterRow(Guid.NewGuid(), $"n-{i}", null))
            .ToList();

        await using (var session = factory.OpenStatelessSession())
        {
            await InsertMultiple(session, api, rows);
            await InsertMultiple(session, api, nullableRows);

            foreach (var row in rows)
            {
                row.Notes += "-v1";
            }

            foreach (var row in nullableRows)
            {
                row.Notes += "-v1";
            }

            await UpdateMultiple(session, api, rows);
            await UpdateMultiple(session, api, nullableRows);
        }

        await Assert.That(rows.Select(row => row.Version).SequenceEqual([1, 1, 1, 1, 1])).IsTrue();
        await Assert
            .That(nullableRows.Select(row => row.Version).SequenceEqual([2L, 2L, 2L]))
            .IsTrue();

        // Move rows 1 and 3 forward externally: conflict must attribute index 1 and roll back all.
        await ExecuteAsync(
            dataSource,
            "UPDATE unnest_counter_rows SET notes = 'rival-3', version = 9 WHERE id = $1",
            cmd => cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = rows[3].Id })
        );
        await ExecuteAsync(
            dataSource,
            "UPDATE unnest_counter_rows SET notes = 'rival-1', version = 7 WHERE id = $1",
            cmd => cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = rows[1].Id })
        );

        foreach (var row in rows)
        {
            row.Notes = "batch-edited";
        }

        await using var conflictSession = factory.OpenStatelessSession();
        var failure = await Assert
            .That(async () => await UpdateMultiple(conflictSession, api, rows))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(UnnestCounterRow));
        await Assert.That(failure.Identifier).IsEqualTo(rows[1].Id);
        await Assert.That(rows.Select(row => row.Version).SequenceEqual([1, 1, 1, 1, 1])).IsTrue();
        await Assert
            .That(await ScalarTextAsync(dataSource, "unnest_counter_rows", "notes", rows[0].Id))
            .IsEqualTo("init-0-v1");
        await Assert
            .That(await ScalarTextAsync(dataSource, "unnest_counter_rows", "notes", rows[1].Id))
            .IsEqualTo("rival-1");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task XminUpdatesStoreReturnedVersionsAndRollBackOnConflictOrConverterRejection(
        SessionApi api
    )
    {
        await using var schema = await UnnestSchema.CreateAsync(
            database,
            """
            CREATE TABLE unnest_xmin_rows (
                id uuid PRIMARY KEY,
                body text NOT NULL
            );
            CREATE TABLE unnest_converted_xmin_rows (
                id uuid PRIMARY KEY,
                body text NOT NULL
            );
            """
        );
        await using var dataSource = schema.OpenSlimWithArrays();
        var factory = XminFactory(dataSource);

        var rows = Enumerable
            .Range(0, 3)
            .Select(i => new UnnestXminRow(Guid.NewGuid(), $"v1-{i}"))
            .ToList();
        var converted = Enumerable
            .Range(0, 2)
            .Select(i => new UnnestConvertedXminRow(Guid.NewGuid(), $"c1-{i}"))
            .ToList();

        await using var session = factory.OpenStatelessSession();

        await InsertMultiple(session, api, rows);
        await InsertMultiple(session, api, converted);

        var initialXmins = rows.Select(row => row.Version).ToArray();

        foreach (var row in rows)
        {
            row.Body += "-v2";
        }

        await UpdateMultiple(session, api, rows);

        for (var i = 0; i < rows.Count; i++)
        {
            await Assert.That(rows[i].Version).IsNotEqualTo(initialXmins[i]);
            await Assert
                .That(await XminAsync(dataSource, "unnest_xmin_rows", rows[i].Id))
                .IsEqualTo(rows[i].Version);
        }

        // Duplicate key in one batch returns fewer ordinals and rolls back.
        var dup = rows[0];
        var oldVersion = dup.Version;

        dup.Body = "dup-edit";

        var dupFailure = await Assert
            .That(async () => await UpdateMultiple(session, api, [dup, dup]))
            .Throws<StaleObjectStateException>();

        await Assert.That(dupFailure!.Identifier).IsEqualTo(dup.Id);
        await Assert.That(dup.Version).IsEqualTo(oldVersion);
        await Assert
            .That(await ScalarTextAsync(dataSource, "unnest_xmin_rows", "body", dup.Id))
            .IsEqualTo("v1-0-v2");

        // Converter rejection during pre-commit verification rolls back cleanly.
        var beforeReject = converted.Select(row => row.Version).ToArray();

        foreach (var row in converted)
        {
            row.Body += "-rejected";
        }

        try
        {
            UnnestStampConverter.Reject = v => throw new FormatException($"Rejected xmin {v}.");

            await Assert
                .That(async () => await UpdateMultiple(session, api, converted))
                .Throws<FormatException>();
        }
        finally
        {
            UnnestStampConverter.Reject = null;
        }

        await Assert
            .That(converted.Select(row => row.Version).SequenceEqual(beforeReject))
            .IsTrue();
        await Assert
            .That(
                await ScalarTextAsync(
                    dataSource,
                    "unnest_converted_xmin_rows",
                    "body",
                    converted[0].Id
                )
            )
            .IsEqualTo("c1-0");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CompositeKeyWithScalarTenantPredicateIsolatesForeignTenant(SessionApi api)
    {
        await using var schema = await UnnestSchema.CreateAsync(
            database,
            """
            CREATE TABLE unnest_tenant_docs (
                tenant_id uuid NOT NULL,
                region text NOT NULL,
                seq integer NOT NULL,
                body text NOT NULL,
                version integer NOT NULL,
                PRIMARY KEY (tenant_id, region, seq)
            );
            """
        );
        await using var dataSource = schema.OpenSlimWithArrays();
        var factory = TenantFactory(dataSource);
        var tenantA = TenantIdentifier.From(Guid.NewGuid());
        var tenantB = TenantIdentifier.From(Guid.NewGuid());

        var docsA = new List<UnnestTenantDoc>
        {
            new(new UnnestDocKey("us", 1), "a-us"),
            new(new UnnestDocKey("eu", 2), "a-eu"),
        };
        var docB = new UnnestTenantDoc(new UnnestDocKey("ap", 3), "b-ap");

        await using (var sessionA = factory.OpenStatelessSession(tenantA))
        {
            await InsertMultiple(sessionA, api, docsA);
        }

        await using (var sessionB = factory.OpenStatelessSession(tenantB))
        {
            await InsertMultiple(sessionB, api, [docB]);
        }

        // Tenant A tries to update its own rows plus a row matching tenant B's composite key.
        var forged = new UnnestTenantDoc(new UnnestDocKey("ap", 3), "hacked-ap");

        docsA[0].Body = "updated-us";
        docsA[1].Body = "updated-eu";

        await using (var sessionA = factory.OpenStatelessSession(tenantA))
        {
            var stale = await Assert
                .That(async () => await UpdateMultiple(sessionA, api, [docsA[0], docsA[1], forged]))
                .Throws<StaleObjectStateException>();

            await Assert.That(stale!.Identifier).IsEqualTo(forged.Id);

            // Tenant A's own rows were rolled back and tenant B's row is untouched.
            await Assert
                .That(await ReadDocBodyAsync(dataSource, tenantA.Value, "us", 1))
                .IsEqualTo("a-us");
            await Assert
                .That(await ReadDocBodyAsync(dataSource, tenantB.Value, "ap", 3))
                .IsEqualTo("b-ap");

            await UpdateMultiple(sessionA, api, docsA);
        }

        await Assert
            .That(await ReadDocBodyAsync(dataSource, tenantA.Value, "us", 1))
            .IsEqualTo("updated-us");
        await Assert
            .That(await ReadDocBodyAsync(dataSource, tenantA.Value, "eu", 2))
            .IsEqualTo("updated-eu");
        await Assert
            .That(await ReadDocBodyAsync(dataSource, tenantB.Value, "ap", 3))
            .IsEqualTo("b-ap");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task FullTypeMatrixRoundTripsNonNullMixedNullAndAllNull(SessionApi api)
    {
        await EnsureQualifiedEnumAsync(database);

        await using var schema = await UnnestSchema.CreateAsync(
            database,
            """
            CREATE TABLE unnest_matrix_rows (
                id integer PRIMARY KEY,
                c_bool boolean NULL,
                c_short smallint NULL,
                c_int integer NULL,
                c_long bigint NULL,
                c_float real NULL,
                c_double double precision NULL,
                c_decimal numeric NULL,
                c_char character(1) NULL,
                c_text text NULL,
                c_guid uuid NULL,
                c_tstz timestamp with time zone NULL,
                c_ts timestamp without time zone NULL,
                c_dto timestamp with time zone NULL,
                c_date date NULL,
                c_time time without time zone NULL,
                c_interval interval NULL,
                c_bytea bytea NULL,
                c_tag text NULL,
                c_int_enum integer NULL,
                c_flags_enum integer NULL,
                c_text_enum text NULL,
                c_mood unnest_mood NULL,
                c_qualified_enum unnest_enum_schema."OrderStatus" NULL,
                c_jsonb jsonb NULL,
                version integer NOT NULL
            );
            """
        );
        await using var dataSource = schema.OpenSlimWithArrays();
        var factory = MatrixFactory(dataSource);

        var rows = new List<UnnestMatrixRow> { new(1), new(2), new(3) };

        await using var session = factory.OpenStatelessSession();
        await InsertMultiple(session, api, rows);

        var g1 = Guid.NewGuid();
        var g2 = Guid.NewGuid();
        var g3 = Guid.NewGuid();
        var utc = new DateTime(2026, 6, 1, 12, 30, 0, DateTimeKind.Utc);
        var local = new DateTime(2026, 6, 1, 12, 30, 0, DateTimeKind.Unspecified);
        var dto = new DateTimeOffset(2026, 6, 2, 8, 15, 0, TimeSpan.Zero);

        // Non-null (3 rows — exercises pooled ArraySegment slice length < rented capacity).
        Populate(
            rows[0],
            true,
            1,
            10,
            100L,
            1.5f,
            2.5d,
            10.25m,
            'A',
            "one",
            g1,
            utc,
            local,
            dto,
            new DateOnly(2026, 1, 1),
            new TimeOnly(1, 2, 3),
            TimeSpan.FromSeconds(5),
            [1, 2],
            new UnnestTag("t1"),
            UnnestPriority.Low,
            UnnestPermissions.Read,
            UnnestTextState.Draft,
            UnnestMood.Calm,
            UnnestOrderStatus.Pending,
            new UnnestPayload("p1", 1)
        );
        Populate(
            rows[1],
            false,
            2,
            20,
            200L,
            2.5f,
            3.5d,
            20.50m,
            'B',
            "two",
            g2,
            utc.AddDays(1),
            local.AddDays(1),
            dto.AddDays(1),
            new DateOnly(2026, 2, 2),
            new TimeOnly(4, 5, 6),
            TimeSpan.FromMinutes(2),
            [3, 4, 5],
            new UnnestTag("t2"),
            UnnestPriority.High,
            UnnestPermissions.Read | UnnestPermissions.Write,
            UnnestTextState.Published,
            UnnestMood.Focused,
            UnnestOrderStatus.Active,
            new UnnestPayload("p2", 2)
        );
        Populate(
            rows[2],
            true,
            3,
            30,
            300L,
            3.5f,
            4.5d,
            30.75m,
            'C',
            "three",
            g3,
            utc.AddDays(2),
            local.AddDays(2),
            dto.AddDays(2),
            new DateOnly(2026, 3, 3),
            new TimeOnly(7, 8, 9),
            TimeSpan.FromHours(1),
            [6],
            new UnnestTag("t3"),
            UnnestPriority.Low,
            UnnestPermissions.Write,
            UnnestTextState.Draft,
            UnnestMood.Calm,
            UnnestOrderStatus.Closed,
            new UnnestPayload("p3", 3)
        );

        await UpdateMultiple(session, api, rows);

        var loaded = await GetMatrixAsync(session, api, 2);

        await Assert.That(loaded!.CBool).IsFalse();
        await Assert.That(loaded.CShort).IsEqualTo((short)2);
        await Assert.That(loaded.CInt).IsEqualTo(20);
        await Assert.That(loaded.CLong).IsEqualTo(200L);
        await Assert.That(loaded.CFloat).IsEqualTo(2.5f);
        await Assert.That(loaded.CDouble).IsEqualTo(3.5d);
        await Assert.That(loaded.CDecimal).IsEqualTo(20.50m);
        await Assert.That(loaded.CChar).IsEqualTo('B');
        await Assert.That(loaded.CText).IsEqualTo("two");
        await Assert.That(loaded.CGuid).IsEqualTo(g2);
        await Assert.That(loaded.CTimestampTz).IsEqualTo(utc.AddDays(1));
        await Assert.That(loaded.CTimestamp).IsEqualTo(local.AddDays(1));
        await Assert.That(loaded.CDateTimeOffset).IsEqualTo(dto.AddDays(1));
        await Assert.That(loaded.CDateOnly).IsEqualTo(new DateOnly(2026, 2, 2));
        await Assert.That(loaded.CTimeOnly).IsEqualTo(new TimeOnly(4, 5, 6));
        await Assert.That(loaded.CTimeSpan).IsEqualTo(TimeSpan.FromMinutes(2));
        await Assert.That(loaded.CBytea!.SequenceEqual(new byte[] { 3, 4, 5 })).IsTrue();
        await Assert.That(loaded.CTag).IsEqualTo(new UnnestTag("t2"));
        await Assert.That(loaded.CIntEnum).IsEqualTo(UnnestPriority.High);
        await Assert
            .That(loaded.CFlagsEnum)
            .IsEqualTo(UnnestPermissions.Read | UnnestPermissions.Write);
        await Assert.That(loaded.CTextEnum).IsEqualTo(UnnestTextState.Published);
        await Assert.That(loaded.CMood).IsEqualTo(UnnestMood.Focused);
        await Assert.That(loaded.CQualifiedEnum).IsEqualTo(UnnestOrderStatus.Active);
        await Assert.That(loaded.CJsonb).IsEqualTo(new UnnestPayload("p2", 2));
        await Assert.That(loaded.Version).IsEqualTo(1);

        // Mixed null (row 2 cleared, rows 1 and 3 kept).
        Clear(rows[1]);
        await UpdateMultiple(session, api, rows);

        var mixedNull = await GetMatrixAsync(session, api, 2);

        await AssertAllMatrixColumnsNullAsync(mixedNull!, expectedVersion: 2);

        // All null across every nullable column.
        foreach (var row in rows)
        {
            Clear(row);
        }

        await UpdateMultiple(session, api, rows);

        for (var id = 1; id <= 3; id++)
        {
            var empty = await GetMatrixAsync(session, api, id);

            await AssertAllMatrixColumnsNullAsync(empty!, expectedVersion: 3);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ByteAndSByteEntitiesFallBackToBatchEndToEnd(SessionApi api)
    {
        await using var schema = await UnnestSchema.CreateAsync(
            database,
            """
            CREATE TABLE unnest_byte_rows (
                id integer PRIMARY KEY,
                flags smallint NOT NULL,
                "offset" smallint NOT NULL,
                version integer NOT NULL
            );
            """
        );
        await using var dataSource = schema.OpenSlimWithArrays();
        var factory = SessionFactory.Create(NpgsqlProvider.Create(dataSource), catalog =>
            catalog.Add<UnnestByteRowPersistence, UnnestByteRow, int, UnnestByteRowSnapshot>()
        );

        await Assert
            .That(
                SupportsSlices<
                    UnnestByteRowPersistence,
                    UnnestByteRow,
                    int,
                    UnnestByteRowSnapshot
                >()
            )
            .IsFalse();

        var rows = new List<UnnestByteRow> { new(1, 10, -3), new(2, 200, 120) };

        await using var session = factory.OpenStatelessSession();
        await InsertMultiple(session, api, rows);

        rows[0].Flags = 11;
        rows[0].Offset = -4;
        rows[1].Flags = 201;
        rows[1].Offset = 121;

        await UpdateMultiple(session, api, rows);

        await Assert.That(rows.Select(row => row.Version).SequenceEqual([1, 1])).IsTrue();

        for (var i = 0; i < rows.Count; i++)
        {
            await using var cmd = dataSource.CreateCommand(
                "SELECT flags, \"offset\", version FROM unnest_byte_rows WHERE id = $1"
            );

            cmd.Parameters.Add(new NpgsqlParameter<int> { TypedValue = rows[i].Id });

            await using var reader = await cmd.ExecuteReaderAsync();

            await Assert.That(await reader.ReadAsync()).IsTrue();
            await Assert.That(reader.GetInt16(0)).IsEqualTo((short)rows[i].Flags);
            await Assert.That(reader.GetInt16(1)).IsEqualTo((short)rows[i].Offset);
            await Assert.That(reader.GetInt32(2)).IsEqualTo(1);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CompositeKeyWithNativeEnumLeafCastsKeyInWhereClause(SessionApi api)
    {
        await EnsureQualifiedEnumAsync(database);

        await using var schema = await UnnestSchema.CreateAsync(
            database,
            """
            CREATE TABLE unnest_enum_key_docs (
                mood unnest_mood NOT NULL,
                seq integer NOT NULL,
                body text NOT NULL,
                version integer NOT NULL,
                PRIMARY KEY (mood, seq)
            );
            """
        );
        await using var dataSource = schema.OpenSlimWithArrays();
        var statements = new CapturedStatements();
        var diagnostics = new SessionDiagnostics { LoggerFactory = statements };

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            catalog =>
                catalog.Add<
                    UnnestEnumKeyDocPersistence,
                    UnnestEnumKeyDoc,
                    UnnestEnumKey,
                    UnnestEnumKeyDocSnapshot
                >(),
            TenantIsolation.None,
            diagnostics
        );

        var docs = new List<UnnestEnumKeyDoc>
        {
            new(new UnnestEnumKey(UnnestMood.Calm, 1), "init-calm"),
            new(new UnnestEnumKey(UnnestMood.Focused, 2), "init-focused"),
        };

        await using var session = factory.OpenStatelessSession();
        await InsertMultiple(session, api, docs);

        docs[0].Body = "updated-calm";
        docs[1].Body = "updated-focused";

        await UpdateMultiple(session, api, docs);

        var updateCommands = statements.ExecutedCommands("UPDATE");

        await Assert.That(updateCommands).HasSingleItem();
        await Assert.That(updateCommands[0]).Contains("FROM unnest(");
        await Assert.That(updateCommands[0]).Contains("::\"unnest_mood\"");
        await Assert.That(statements.ExecutedBatchStatements("UPDATE")).IsEmpty();
        await Assert.That(docs.Select(doc => doc.Version).SequenceEqual([1, 1])).IsTrue();

        foreach (var doc in docs)
        {
            await using var cmd = dataSource.CreateCommand(
                "SELECT body, version FROM unnest_enum_key_docs WHERE mood = $1::unnest_mood AND seq = $2"
            );

            cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = doc.Id.Mood.ToString() });
            cmd.Parameters.Add(new NpgsqlParameter<int> { TypedValue = doc.Id.Seq });

            await using var reader = await cmd.ExecuteReaderAsync();

            await Assert.That(await reader.ReadAsync()).IsTrue();
            await Assert.That(reader.GetString(0)).IsEqualTo(doc.Body);
            await Assert.That(reader.GetInt32(1)).IsEqualTo(1);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task StaleRowTakesPrecedenceOverReturnedXminConverterRejection(SessionApi api)
    {
        await using var schema = await UnnestSchema.CreateAsync(
            database,
            """
            CREATE TABLE unnest_converted_xmin_rows (
                id uuid PRIMARY KEY,
                body text NOT NULL
            );
            """
        );
        await using var dataSource = schema.OpenSlimWithArrays();
        var factory = XminFactory(dataSource);
        var rows = Enumerable
            .Range(0, 3)
            .Select(i => new UnnestConvertedXminRow(Guid.NewGuid(), $"v1-{i}"))
            .ToList();

        await using var session = factory.OpenStatelessSession();
        await InsertMultiple(session, api, rows);

        var before = rows.Select(row => row.Version).ToArray();

        // Advance row 1 externally so it is stale, while arming converter rejection for returned rows.
        await ExecuteAsync(
            dataSource,
            "UPDATE unnest_converted_xmin_rows SET body = 'rival-1' WHERE id = $1",
            cmd => cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = rows[1].Id })
        );

        foreach (var row in rows)
        {
            row.Body = "batch-edit";
        }

        try
        {
            UnnestStampConverter.Reject = v => throw new FormatException($"Rejected xmin {v}.");

            var failure = await Assert
                .That(async () => await UpdateMultiple(session, api, rows))
                .Throws<StaleObjectStateException>();

            await Assert.That(failure!.Identifier).IsEqualTo(rows[1].Id);
        }
        finally
        {
            UnnestStampConverter.Reject = null;
        }

        await Assert.That(rows.Select(row => row.Version).SequenceEqual(before)).IsTrue();
        await Assert
            .That(
                await ScalarTextAsync(dataSource, "unnest_converted_xmin_rows", "body", rows[0].Id)
            )
            .IsEqualTo("v1-0");
        await Assert
            .That(
                await ScalarTextAsync(dataSource, "unnest_converted_xmin_rows", "body", rows[1].Id)
            )
            .IsEqualTo("rival-1");
    }

    [Test]
    [MatrixDataSource]
    public async Task SlimDataSourceWithoutEnableArraysFallsBackTransparentlyAndRepeatsCleanly(
        [Matrix(false, true)] bool insideTransaction,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        await using var schema = await UnnestSchema.CreateAsync(
            database,
            """
            CREATE TABLE unnest_counter_rows (
                id uuid PRIMARY KEY,
                notes text NULL,
                version integer NOT NULL
            );
            """
        );
        await using var dataSource = schema.OpenSlimWithoutArrays();

        // Fail explicitly unless the slim data source rejects array binding as expected.
        Exception? probeFailure = null;

        try
        {
            await using var probe = dataSource.CreateCommand("SELECT unnest($1)");

            probe.Parameters.Add(
                new NpgsqlParameter<ArraySegment<int>>
                {
                    TypedValue = new ArraySegment<int>([1, 2]),
                }
            );

            await probe.ExecuteReaderAsync();
        }
        catch (Exception ex)
        {
            probeFailure = ex;
        }

        await Assert.That(probeFailure is InvalidCastException or NotSupportedException).IsTrue();

        var statements = new CapturedStatements();
        var factory = CounterFactory(
            dataSource,
            new SessionDiagnostics { LoggerFactory = statements }
        );
        var rows = Enumerable
            .Range(0, 3)
            .Select(i => new UnnestCounterRow(Guid.NewGuid(), $"plain-{i}", 0))
            .ToList();

        await using var session = factory.OpenStatelessSession();
        await InsertMultiple(session, api, rows);

        if (insideTransaction)
        {
            await using var transaction =
                api == SessionApi.Sync
                    ? session.BeginTransaction()
                    : await session.BeginTransactionAsync();

            foreach (var row in rows)
            {
                row.Notes += "-tx1";
            }

            await UpdateMultiple(session, api, rows);

            await Assert.That(statements.ExecutedBatchStatements("UPDATE")).Count().IsEqualTo(3);
            await Assert.That(statements.ExecutedCommands("UPDATE")).IsEmpty();
            await Assert.That(statements.Errors).IsEmpty();

            foreach (var row in rows)
            {
                row.Notes += "-tx2";
            }

            await UpdateMultiple(session, api, rows);

            if (api == SessionApi.Sync)
            {
                transaction.Commit();
            }
            else
            {
                await transaction.CommitAsync();
            }
        }
        else
        {
            foreach (var row in rows)
            {
                row.Notes += "-u1";
            }

            await UpdateMultiple(session, api, rows);

            await Assert.That(statements.ExecutedBatchStatements("UPDATE")).Count().IsEqualTo(3);
            await Assert.That(statements.ExecutedCommands("UPDATE")).IsEmpty();
            await Assert.That(statements.Errors).IsEmpty();

            foreach (var row in rows)
            {
                row.Notes += "-u2";
            }

            await UpdateMultiple(session, api, rows);
        }

        await Assert.That(statements.ExecutedBatchStatements("UPDATE")).Count().IsEqualTo(6);
        await Assert.That(statements.ExecutedCommands("UPDATE")).IsEmpty();
        await Assert.That(statements.Errors).IsEmpty();
        await Assert.That(rows.Select(row => row.Version).SequenceEqual([2, 2, 2])).IsTrue();

        var expectedSuffix = insideTransaction ? "-tx1-tx2" : "-u1-u2";

        for (var i = 0; i < rows.Count; i++)
        {
            await Assert
                .That(await ScalarTextAsync(dataSource, "unnest_counter_rows", "notes", rows[i].Id))
                .IsEqualTo($"plain-{i}{expectedSuffix}");
        }
    }

    private static void Populate(
        UnnestMatrixRow row,
        bool? cBool,
        short? cShort,
        int? cInt,
        long? cLong,
        float? cFloat,
        double? cDouble,
        decimal? cDecimal,
        char? cChar,
        string? cText,
        Guid? cGuid,
        DateTime? cTstz,
        DateTime? cTs,
        DateTimeOffset? cDto,
        DateOnly? cDate,
        TimeOnly? cTime,
        TimeSpan? cInterval,
        byte[]? cBytea,
        UnnestTag? cTag,
        UnnestPriority? cIntEnum,
        UnnestPermissions? cFlagsEnum,
        UnnestTextState? cTextEnum,
        UnnestMood? cMood,
        UnnestOrderStatus? cQualifiedEnum,
        UnnestPayload? cJsonb
    )
    {
        row.CBool = cBool;
        row.CShort = cShort;
        row.CInt = cInt;
        row.CLong = cLong;
        row.CFloat = cFloat;
        row.CDouble = cDouble;
        row.CDecimal = cDecimal;
        row.CChar = cChar;
        row.CText = cText;
        row.CGuid = cGuid;
        row.CTimestampTz = cTstz;
        row.CTimestamp = cTs;
        row.CDateTimeOffset = cDto;
        row.CDateOnly = cDate;
        row.CTimeOnly = cTime;
        row.CTimeSpan = cInterval;
        row.CBytea = cBytea;
        row.CTag = cTag;
        row.CIntEnum = cIntEnum;
        row.CFlagsEnum = cFlagsEnum;
        row.CTextEnum = cTextEnum;
        row.CMood = cMood;
        row.CQualifiedEnum = cQualifiedEnum;
        row.CJsonb = cJsonb;
    }

    private static void Clear(UnnestMatrixRow row) =>
        Populate(
            row,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null
        );

    private static bool SupportsSlices<TPersistence, TEntity, TId, TSnapshot>()
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct => TPersistence.SupportsUpdateSlices;

    private static async Task AssertAllMatrixColumnsNullAsync(
        UnnestMatrixRow row,
        int expectedVersion
    )
    {
        await Assert.That(row.CBool).IsNull();
        await Assert.That(row.CShort).IsNull();
        await Assert.That(row.CInt).IsNull();
        await Assert.That(row.CLong).IsNull();
        await Assert.That(row.CFloat).IsNull();
        await Assert.That(row.CDouble).IsNull();
        await Assert.That(row.CDecimal).IsNull();
        await Assert.That(row.CChar).IsNull();
        await Assert.That(row.CText).IsNull();
        await Assert.That(row.CGuid).IsNull();
        await Assert.That(row.CTimestampTz).IsNull();
        await Assert.That(row.CTimestamp).IsNull();
        await Assert.That(row.CDateTimeOffset).IsNull();
        await Assert.That(row.CDateOnly).IsNull();
        await Assert.That(row.CTimeOnly).IsNull();
        await Assert.That(row.CTimeSpan).IsNull();
        await Assert.That(row.CBytea).IsNull();
        await Assert.That(row.CTag).IsNull();
        await Assert.That(row.CIntEnum).IsNull();
        await Assert.That(row.CFlagsEnum).IsNull();
        await Assert.That(row.CTextEnum).IsNull();
        await Assert.That(row.CMood).IsNull();
        await Assert.That(row.CQualifiedEnum).IsNull();
        await Assert.That(row.CJsonb).IsNull();
        await Assert.That(row.Version).IsEqualTo(expectedVersion);
    }

    private static SessionFactory CounterFactory(
        NpgsqlDataSource dataSource,
        SessionDiagnostics? diagnostics = null
    ) =>
        SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            catalog =>
            {
                catalog.Add<
                    UnnestCounterRowPersistence,
                    UnnestCounterRow,
                    Guid,
                    UnnestCounterRowSnapshot
                >();
                catalog.Add<
                    UnnestNullableCounterRowPersistence,
                    UnnestNullableCounterRow,
                    Guid,
                    UnnestNullableCounterRowSnapshot
                >();
            },
            TenantIsolation.None,
            diagnostics ?? SessionDiagnostics.None
        );

    private static SessionFactory XminFactory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), catalog =>
        {
            catalog.Add<UnnestXminRowPersistence, UnnestXminRow, Guid, UnnestXminRowSnapshot>();
            catalog.Add<
                UnnestConvertedXminRowPersistence,
                UnnestConvertedXminRow,
                Guid,
                UnnestConvertedXminRowSnapshot
            >();
        });

    private static SessionFactory TenantFactory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), catalog =>
            catalog.Add<
                UnnestTenantDocPersistence,
                UnnestTenantDoc,
                UnnestDocKey,
                UnnestTenantDocSnapshot
            >()
        );

    private static SessionFactory MatrixFactory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), catalog =>
            catalog.Add<UnnestMatrixRowPersistence, UnnestMatrixRow, int, UnnestMatrixRowSnapshot>()
        );

    private static async Task EnsureQualifiedEnumAsync(ScenarioDatabase database)
    {
        await using var cmd = database.DataSource.CreateCommand(
            """
            BEGIN;
            SELECT pg_advisory_xact_lock(14200142);
            CREATE SCHEMA IF NOT EXISTS unnest_enum_schema;
            DO $$
            BEGIN
                IF NOT EXISTS (
                    SELECT 1
                    FROM pg_type t
                    JOIN pg_namespace n ON n.oid = t.typnamespace
                    WHERE n.nspname = 'public' AND t.typname = 'unnest_mood'
                ) THEN
                    CREATE TYPE public.unnest_mood AS ENUM ('Calm', 'Focused');
                END IF;
                IF NOT EXISTS (
                    SELECT 1
                    FROM pg_type t
                    JOIN pg_namespace n ON n.oid = t.typnamespace
                    WHERE n.nspname = 'unnest_enum_schema' AND t.typname = 'OrderStatus'
                ) THEN
                    CREATE TYPE unnest_enum_schema."OrderStatus" AS ENUM ('Pending', 'Active', 'Closed');
                END IF;
            END $$;
            COMMIT;
            """
        );

        await cmd.ExecuteNonQueryAsync();
    }

    private static async ValueTask InsertMultiple<TEntity>(
        IStatelessSession session,
        SessionApi api,
        List<TEntity> entities
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.InsertMultiple(entities);
        }
        else
        {
            await session.InsertMultipleAsync(entities);
        }
    }

    private static async ValueTask UpdateMultiple<TEntity>(
        IStatelessSession session,
        SessionApi api,
        List<TEntity> entities
    )
        where TEntity : class
    {
        if (api == SessionApi.Sync)
        {
            session.UpdateMultiple(entities);
        }
        else
        {
            await session.UpdateMultipleAsync(entities);
        }
    }

    private static async ValueTask<UnnestMatrixRow?> GetMatrixAsync(
        IStatelessSession session,
        SessionApi api,
        int id
    ) =>
        api == SessionApi.Sync
            ? session.Get<UnnestMatrixRow, int>(id)
            : await session.GetAsync<UnnestMatrixRow, int>(id);

    private static async Task ExecuteAsync(
        NpgsqlDataSource dataSource,
        string sql,
        Action<NpgsqlCommand> configure
    )
    {
        await using var cmd = dataSource.CreateCommand(sql);

        configure(cmd);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<string?> ScalarTextAsync(
        NpgsqlDataSource dataSource,
        string table,
        string column,
        Guid id
    )
    {
        await using var cmd = dataSource.CreateCommand(
            $"SELECT {column} FROM {table} WHERE id = $1"
        );

        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return await cmd.ExecuteScalarAsync() as string;
    }

    private static async Task<uint> XminAsync(NpgsqlDataSource dataSource, string table, Guid id)
    {
        await using var cmd = dataSource.CreateCommand(
            $"SELECT xmin::text::bigint FROM {table} WHERE id = $1"
        );

        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (uint)(long)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task<string?> ReadDocBodyAsync(
        NpgsqlDataSource dataSource,
        Guid tenantId,
        string region,
        int seq
    )
    {
        await using var cmd = dataSource.CreateCommand(
            "SELECT body FROM unnest_tenant_docs WHERE tenant_id = $1 AND region = $2 AND seq = $3"
        );

        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantId });
        cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = region });
        cmd.Parameters.Add(new NpgsqlParameter<int> { TypedValue = seq });

        return await cmd.ExecuteScalarAsync() as string;
    }

    private sealed class UnnestSchema(ScenarioDatabase database, string name) : IAsyncDisposable
    {
        public string Name => name;

        public static async Task<UnnestSchema> CreateAsync(ScenarioDatabase database, string ddl)
        {
            var name = $"unnest_{Guid.NewGuid():N}";
            var escaped = $"\"{name}\"";

            await using var cmd = database.DataSource.CreateCommand(
                $"BEGIN; CREATE SCHEMA {escaped}; SET LOCAL search_path TO {escaped}, public; {ddl} COMMIT;"
            );

            await cmd.ExecuteNonQueryAsync();

            return new UnnestSchema(database, name);
        }

        public NpgsqlDataSource OpenSlimWithArrays() =>
            new NpgsqlSlimDataSourceBuilder(ConnectionString()).EnableArrays().Build();

        public NpgsqlDataSource OpenSlimWithoutArrays() =>
            new NpgsqlSlimDataSourceBuilder(ConnectionString()).Build();

        public async ValueTask DisposeAsync()
        {
            await using var cmd = database.DataSource.CreateCommand(
                $"DROP SCHEMA IF EXISTS \"{name}\" CASCADE"
            );

            await cmd.ExecuteNonQueryAsync();
        }

        private string ConnectionString() =>
            new NpgsqlConnectionStringBuilder(database.ConnectionString)
            {
                SearchPath = $"{name},public",
            }.ConnectionString;
    }

    private sealed class CapturedStatements : ILoggerFactory
    {
        private readonly ConcurrentQueue<(LogLevel Level, int EventId, string Statement)> _entries =
            new();

        public IReadOnlyList<string> ExecutedCommands(string prefix) =>
            [
                .. _entries
                    .Where(entry =>
                        entry.EventId == TorporDiagnostics.StatementExecutedEventId
                        && entry.Statement.StartsWith(prefix, StringComparison.Ordinal)
                    )
                    .Select(entry => entry.Statement),
            ];

        public IReadOnlyList<string> ExecutedBatchStatements(string prefix) =>
            [
                .. _entries
                    .Where(entry =>
                        entry.EventId == TorporDiagnostics.BatchStatementExecutedEventId
                        && entry.Statement.StartsWith(prefix, StringComparison.Ordinal)
                    )
                    .Select(entry => entry.Statement),
            ];

        public IReadOnlyList<string> Errors =>
            [
                .. _entries
                    .Where(entry => entry.Level >= LogLevel.Error)
                    .Select(entry => entry.Statement),
            ];

        public ILogger CreateLogger(string categoryName) => new Logger(this);

        public void AddProvider(ILoggerProvider provider) { }

        public void Dispose() { }

        private sealed class Logger(CapturedStatements owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            )
            {
                var statement = string.Empty;

                if (state is IReadOnlyList<KeyValuePair<string, object?>> pairs)
                {
                    foreach (var pair in pairs)
                    {
                        if (pair.Key == "Statement" && pair.Value is string text)
                        {
                            statement = text;

                            break;
                        }
                    }
                }

                owner._entries.Enqueue((logLevel, eventId.Id, statement));
            }
        }
    }
}
