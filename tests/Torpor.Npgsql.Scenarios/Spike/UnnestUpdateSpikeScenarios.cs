using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Ordering.Domain.Customers;
using Ordering.Domain.Orders;
using Ordering.Persistence.Customers;
using Ordering.Persistence.Orders;
using Torpor.Npgsql.Binding;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;

namespace Torpor.Npgsql.Scenarios.Spike;

/// <summary>
/// Executable spike proofs for checked <c>UpdateMultiple</c> via PostgreSQL
/// <c>UPDATE ... FROM unnest(...) WITH ORDINALITY ... RETURNING v.ord</c> (branch
/// <c>spike/unnest-update</c>, not for merge): covers checked writes, stale attribution,
/// out-of-order <c>xmin</c> write-back, converter failures before commit, composite keys with a
/// scalar tenant predicate, duplicate keys in one batch, autocommit partial updates, and an
/// AOT-safe scalar/converter/enum/<c>jsonb</c>/array type matrix over
/// <see cref="NpgsqlSlimDataSourceBuilder"/> with <c>EnableArrays()</c> and zero reflection.
/// </summary>
public abstract class UnnestUpdateSpikeScenarios(ScenarioDatabase database)
{
    [Flags]
    private enum SpikePermissions
    {
        None = 0,
        Read = 1,
        Write = 2,
    }

    private enum SpikePriority
    {
        Low = 0,
        High = 1,
    }

    private sealed class CounterRow(Guid id, string? notes, int version, long? nullableVersion)
    {
        public Guid Id { get; } = id;

        public string? Notes { get; set; } = notes;

        public int Version { get; set; } = version;

        public long? NullableVersion { get; set; } = nullableVersion;
    }

    private sealed class XminRow(Guid id, string body, uint version)
    {
        public Guid Id { get; } = id;

        public string Body { get; set; } = body;

        public uint Version { get; set; } = version;
    }

    [Test]
    public async Task CounterVersionedUnnestUpdatesAllRowsAndAdvancesVersionsOnlyAfterCommit()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TABLE rows (
                id uuid PRIMARY KEY,
                notes text NULL,
                version integer NOT NULL,
                nullable_version bigint NULL
            );
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var rows = new CounterRow[10];
        for (var i = 0; i < rows.Length; i++)
        {
            var id = Guid.NewGuid();
            rows[i] = new CounterRow(id, $"note-{i}", version: 0, nullableVersion: 1L);

            await ExecuteAsync(
                source,
                $"INSERT INTO {schema.Name}.rows (id, notes, version, nullable_version) VALUES ($1, $2, $3, $4)",
                cmd =>
                {
                    cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
                    cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = $"note-{i}" });
                    cmd.Parameters.Add(new NpgsqlParameter<int> { TypedValue = 0 });
                    cmd.Parameters.Add(new NpgsqlParameter<long> { TypedValue = 1L });
                }
            );
        }

        foreach (var row in rows)
        {
            row.Notes = row.Notes + "-updated";
        }

        await ExecuteCounterBatchAsync(source, schema.Name, rows, injectNullExpectedOnIndex: null);

        for (var i = 0; i < rows.Length; i++)
        {
            await Assert.That(rows[i].Version).IsEqualTo(1);
            await Assert.That(rows[i].NullableVersion).IsEqualTo(2L);

            var stored = await ReadCounterStateAsync(source, schema.Name, rows[i].Id);
            await Assert.That(stored.Notes).IsEqualTo($"note-{i}-updated");
            await Assert.That(stored.Version).IsEqualTo(1);
            await Assert.That(stored.NullableVersion).IsEqualTo(2L);
        }

        // Passing NULL as expected nullable counter must not match row 1's non-null DB version (2L).
        var stale = await Assert
            .That(() =>
                ExecuteCounterBatchAsync(source, schema.Name, rows, injectNullExpectedOnIndex: 1)
            )
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.EntityType).IsEqualTo(typeof(CounterRow));
        await Assert.That(stale.Identifier).IsEqualTo(rows[1].Id);

        for (var i = 0; i < rows.Length; i++)
        {
            await Assert.That(rows[i].Version).IsEqualTo(1);
            await Assert.That(rows[i].NullableVersion).IsEqualTo(2L);
        }
    }

    [Test]
    public async Task CounterVersionConflictAttributesFirstStaleEntityInInputOrderAndRollsBack()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TABLE rows (
                id uuid PRIMARY KEY,
                notes text NULL,
                version integer NOT NULL,
                nullable_version bigint NULL
            );
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var rows = new CounterRow[5];
        for (var i = 0; i < rows.Length; i++)
        {
            var id = Guid.NewGuid();
            rows[i] = new CounterRow(id, $"init-{i}", version: 0, nullableVersion: 1L);

            await ExecuteAsync(
                source,
                $"INSERT INTO {schema.Name}.rows (id, notes, version, nullable_version) VALUES ($1, $2, 0, 1)",
                cmd =>
                {
                    cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
                    cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = $"init-{i}" });
                }
            );
        }

        // Make rows at index 3 AND index 1 stale: attribution must still name index 1 (input order),
        // even when RETURNING rows come back in another order.
        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.rows SET notes = 'rival-3', version = 9 WHERE id = $1",
            cmd => cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = rows[3].Id })
        );
        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.rows SET notes = 'rival-1', version = 7 WHERE id = $1",
            cmd => cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = rows[1].Id })
        );

        foreach (var row in rows)
        {
            row.Notes = "batch-edited";
        }

        var failure = await Assert
            .That(() =>
                ExecuteCounterBatchAsync(
                    source,
                    schema.Name,
                    rows,
                    injectNullExpectedOnIndex: null,
                    reverseReturningOrder: true
                )
            )
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(CounterRow));
        await Assert.That(failure.Identifier).IsEqualTo(rows[1].Id);

        // Matched rows (0, 2, 4) were rolled back; stale rows kept rival state; instances kept old versions.
        for (var i = 0; i < rows.Length; i++)
        {
            await Assert.That(rows[i].Version).IsEqualTo(0);
            var stored = await ReadCounterStateAsync(source, schema.Name, rows[i].Id);

            if (i is 1 or 3)
            {
                await Assert.That(stored.Notes).IsEqualTo($"rival-{i}");
            }
            else
            {
                await Assert.That(stored.Notes).IsEqualTo($"init-{i}");
                await Assert.That(stored.Version).IsEqualTo(0);
            }
        }
    }

    [Test]
    public async Task XminVersionedUnnestReturnsNewXminsAndHandlesOutOfOrderAttributionAndConverterFailure()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TABLE stamped (
                id uuid PRIMARY KEY,
                body text NOT NULL
            );
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var rows = new XminRow[4];
        for (var i = 0; i < rows.Length; i++)
        {
            var id = Guid.NewGuid();
            await using var insert = source.CreateCommand(
                $"INSERT INTO {schema.Name}.stamped (id, body) VALUES ($1, $2) RETURNING xmin"
            );
            insert.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
            insert.Parameters.Add(new NpgsqlParameter<string> { TypedValue = $"v1-{i}" });
            var xmin = (uint)(await insert.ExecuteScalarAsync())!;
            rows[i] = new XminRow(id, $"v2-{i}", xmin);
        }

        // First batch succeeds: returns out-of-order (via ORDER BY id DESC on wrapper CTE),
        // verifies returned xmins via converter before commit, commits, then writes back new xmins.
        await ExecuteXminBatchAsync(source, schema.Name, rows, convert: v => v);

        var secondXmins = new uint[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            secondXmins[i] = rows[i].Version;
            rows[i].Body = $"v3-{i}";
            var stored = await ReadXminStateAsync(source, schema.Name, rows[i].Id);
            await Assert.That(stored.Body).IsEqualTo($"v2-{i}");
            await Assert.That(stored.Xmin).IsEqualTo(secondXmins[i]);
        }

        // Second batch using the written-back xmins succeeds again.
        await ExecuteXminBatchAsync(source, schema.Name, rows, convert: v => v);

        for (var i = 0; i < rows.Length; i++)
        {
            await Assert.That(rows[i].Version).IsNotEqualTo(secondXmins[i]);
            rows[i].Body = $"v4-{i}";
        }

        // Converter failure during pre-commit verification must roll back and leave instances untouched.
        var versionsBeforeFailure = new uint[rows.Length];
        for (var i = 0; i < rows.Length; i++)
        {
            versionsBeforeFailure[i] = rows[i].Version;
        }

        var converterFailure = await Assert
            .That(() =>
                ExecuteXminBatchAsync(source, schema.Name, rows, convert: v =>
                    throw new FormatException($"Converter rejected xmin {v}.")
                )
            )
            .Throws<FormatException>();

        await Assert.That(converterFailure!.Message).Contains("Converter rejected xmin");

        for (var i = 0; i < rows.Length; i++)
        {
            await Assert.That(rows[i].Version).IsEqualTo(versionsBeforeFailure[i]);
            var stored = await ReadXminStateAsync(source, schema.Name, rows[i].Id);
            await Assert.That(stored.Body).IsEqualTo($"v3-{i}");
            await Assert.That(stored.Xmin).IsEqualTo(versionsBeforeFailure[i]);
        }

        // Stale xmin on row 2 attributes to row 2 and rolls back.
        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.stamped SET body = 'rival-2' WHERE id = $1",
            cmd => cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = rows[2].Id })
        );

        var stale = await Assert
            .That(() => ExecuteXminBatchAsync(source, schema.Name, rows, convert: v => v))
            .Throws<StaleObjectStateException>();

        await Assert.That(stale!.Identifier).IsEqualTo(rows[2].Id);

        for (var i = 0; i < rows.Length; i++)
        {
            await Assert.That(rows[i].Version).IsEqualTo(versionsBeforeFailure[i]);
            var stored = await ReadXminStateAsync(source, schema.Name, rows[i].Id);
            await Assert.That(stored.Body).IsEqualTo(i == 2 ? "rival-2" : $"v3-{i}");
        }
    }

    [Test]
    public async Task CompositeKeyAndTenantScalarPredicateWorkAndIsolateForeignTenant()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TABLE tenant_docs (
                tenant_id uuid NOT NULL,
                region text NOT NULL,
                seq integer NOT NULL,
                body text NOT NULL,
                version integer NOT NULL,
                PRIMARY KEY (tenant_id, region, seq)
            );
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        await ExecuteAsync(
            source,
            $"INSERT INTO {schema.Name}.tenant_docs (tenant_id, region, seq, body, version) VALUES "
                + "($1, 'us', 1, 'a-us', 0), ($1, 'eu', 2, 'a-eu', 0), ($2, 'ap', 3, 'b-ap', 0)",
            cmd =>
            {
                cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantA });
                cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantB });
            }
        );

        // Including tenant B's composite key inside tenant A's batch must miss row 2 and roll back.
        var foreignStale = await Assert
            .That(() =>
                UpdateTenantDocsAsync(
                    source,
                    schema.Name,
                    tenantA,
                    ["us", "eu", "ap"],
                    [1, 2, 3],
                    ["updated-us", "updated-eu", "hacked-ap"],
                    [0, 0, 0]
                )
            )
            .Throws<StaleObjectStateException>();

        await Assert.That(foreignStale!.Identifier).IsEqualTo("ap:3");
        await Assert
            .That(await ScalarTextAsync(source, schema.Name, tenantA, "us", 1))
            .IsEqualTo("a-us");
        await Assert
            .That(await ScalarTextAsync(source, schema.Name, tenantB, "ap", 3))
            .IsEqualTo("b-ap");

        // Tenant A's own two rows update cleanly while tenant B remains untouched.
        await UpdateTenantDocsAsync(
            source,
            schema.Name,
            tenantA,
            ["us", "eu"],
            [1, 2],
            ["updated-us", "updated-eu"],
            [0, 0]
        );

        await Assert
            .That(await ScalarTextAsync(source, schema.Name, tenantA, "us", 1))
            .IsEqualTo("updated-us");
        await Assert
            .That(await ScalarTextAsync(source, schema.Name, tenantA, "eu", 2))
            .IsEqualTo("updated-eu");
        await Assert
            .That(await ScalarTextAsync(source, schema.Name, tenantB, "ap", 3))
            .IsEqualTo("b-ap");
    }

    [Test]
    public async Task DuplicateKeyInSameBatchIsDetectedAsUnmatchedAndRolledBack()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TABLE rows (
                id uuid PRIMARY KEY,
                notes text NULL,
                version integer NOT NULL,
                nullable_version bigint NULL
            );
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var id = Guid.NewGuid();
        await ExecuteAsync(
            source,
            $"INSERT INTO {schema.Name}.rows (id, notes, version, nullable_version) VALUES ($1, 'orig', 0, 1)",
            cmd => cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id })
        );

        // Sending the same key twice yields 1 RETURNING ord row (not 2), so the batch treats the
        // second slot as unmatched, rolls back, and leaves the stored row at version 0 / 'orig'.
        CounterRow[] duplicate = [new(id, "first-write", 0, 1L), new(id, "second-write", 0, 1L)];

        var failure = await Assert
            .That(() =>
                ExecuteCounterBatchAsync(
                    source,
                    schema.Name,
                    duplicate,
                    injectNullExpectedOnIndex: null
                )
            )
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.Identifier).IsEqualTo(id);

        var stored = await ReadCounterStateAsync(source, schema.Name, id);
        await Assert.That(stored.Notes).IsEqualTo("orig");
        await Assert.That(stored.Version).IsEqualTo(0);
    }

    [Test]
    public async Task AutocommitLeavesPartialUpdatesOnConflictWhereasTransactionRollsBack()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TABLE rows (
                id uuid PRIMARY KEY,
                notes text NULL,
                version integer NOT NULL,
                nullable_version bigint NULL
            );
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var ids = new[] { Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid() };
        for (var i = 0; i < ids.Length; i++)
        {
            await ExecuteAsync(
                source,
                $"INSERT INTO {schema.Name}.rows (id, notes, version, nullable_version) VALUES ($1, $2, 0, 1)",
                cmd =>
                {
                    cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = ids[i] });
                    cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = $"orig-{i}" });
                }
            );
        }

        // Rival moves middle row ahead.
        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.rows SET notes = 'rival-1', version = 5 WHERE id = $1",
            cmd => cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = ids[1] })
        );

        // Execute WITHOUT an explicit transaction (autocommit): PostgreSQL updates rows 0 and 2 and
        // commits before the client reads only 2 of 3 RETURNING rows.
        await using var connection = await source.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            $"UPDATE {schema.Name}.rows AS t SET notes = v.notes, version = v.next_version "
                + "FROM unnest($1, $2, $3, $4) WITH ORDINALITY AS v(id, notes, next_version, expected_version, ord) "
                + "WHERE t.id = v.id AND t.version = v.expected_version RETURNING v.ord",
            connection
        );

        command.Parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = ids });
        command.Parameters.Add(
            new NpgsqlParameter<string[]> { TypedValue = ["new-0", "new-1", "new-2"] }
        );
        command.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = [1, 1, 1] });
        command.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = [0, 0, 0] });

        var matchedCount = 0;
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                matchedCount++;
            }
        }

        await Assert.That(matchedCount).IsEqualTo(2);

        // Partial updates remain committed in DB under autocommit!
        var row0 = await ReadCounterStateAsync(source, schema.Name, ids[0]);
        var row1 = await ReadCounterStateAsync(source, schema.Name, ids[1]);
        var row2 = await ReadCounterStateAsync(source, schema.Name, ids[2]);
        await Assert.That(row0.Notes).IsEqualTo("new-0");
        await Assert.That(row0.Version).IsEqualTo(1);
        await Assert.That(row1.Notes).IsEqualTo("rival-1");
        await Assert.That(row2.Notes).IsEqualTo("new-2");
        await Assert.That(row2.Version).IsEqualTo(1);
    }

    [Test]
    public async Task ScalarNonNullMixedNullAndAllNullArraysRoundTrip()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TABLE scalars (
                id integer PRIMARY KEY,
                c_bool boolean NULL,
                c_smallint smallint NULL,
                c_int integer NULL,
                c_bigint bigint NULL,
                c_real real NULL,
                c_double double precision NULL,
                c_numeric numeric NULL,
                c_text text NULL,
                c_uuid uuid NULL,
                c_tstz timestamp with time zone NULL,
                c_date date NULL,
                c_time time without time zone NULL,
                c_interval interval NULL,
                c_bytea bytea NULL
            );
            INSERT INTO scalars (id) VALUES (1), (2), (3);
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var ids = new[] { 1, 2, 3 };
        var u1 = Guid.NewGuid();
        var u2 = Guid.NewGuid();
        var u3 = Guid.NewGuid();
        var dt1 = new DateTimeOffset(2026, 3, 1, 10, 20, 30, TimeSpan.Zero);
        var dt2 = new DateTimeOffset(2026, 4, 2, 11, 21, 31, TimeSpan.Zero);
        var dt3 = new DateTimeOffset(2026, 5, 3, 12, 22, 32, TimeSpan.Zero);
        var b1 = new byte[] { 1, 2, 3 };
        var b2 = new byte[] { 4, 5 };
        var b3 = new byte[] { 6, 7, 8, 9 };

        // Phase A: all non-null.
        await RunScalarUpdateAsync(
            source,
            schema.Name,
            ids,
            [true, false, true],
            [(short)11, (short)22, (short)33],
            [101, 202, 303],
            [1001L, 2002L, 3003L],
            [1.5f, 2.5f, 3.5f],
            [10.25d, 20.5d, 30.75d],
            [12.34m, 56.78m, 90.12m],
            ["alpha", "beta", "gamma"],
            [u1, u2, u3],
            [dt1, dt2, dt3],
            [new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 2), new DateOnly(2026, 3, 3)],
            [new TimeOnly(1, 2, 3), new TimeOnly(4, 5, 6), new TimeOnly(7, 8, 9)],
            [TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(2), TimeSpan.FromHours(1)],
            [b1, b2, b3]
        );

        await AssertScalarRowAsync(
            source,
            schema.Name,
            2,
            isNullExpected: false,
            false,
            22,
            202,
            2002L,
            2.5f,
            20.5d,
            56.78m,
            "beta",
            u2,
            dt2,
            new DateOnly(2026, 2, 2),
            new TimeOnly(4, 5, 6),
            TimeSpan.FromMinutes(2),
            b2
        );

        // Phase B: mixed null (row 2 null, rows 1 and 3 non-null).
        await RunScalarUpdateAsync(
            source,
            schema.Name,
            ids,
            [false, null, true],
            [(short)12, null, (short)34],
            [102, null, 304],
            [1002L, null, 3004L],
            [1.25f, null, 3.25f],
            [11.5d, null, 31.5d],
            [1.11m, null, 3.33m],
            ["one", null, "three"],
            [u1, null, u3],
            [dt1, null, dt3],
            [new DateOnly(2026, 1, 2), null, new DateOnly(2026, 3, 4)],
            [new TimeOnly(2, 3, 4), null, new TimeOnly(8, 9, 10)],
            [TimeSpan.FromSeconds(20), null, TimeSpan.FromHours(2)],
            [b1, null, b3]
        );

        await AssertScalarRowAsync(source, schema.Name, 2, isNullExpected: true);
        await AssertScalarRowAsync(
            source,
            schema.Name,
            1,
            isNullExpected: false,
            false,
            12,
            102,
            1002L,
            1.25f,
            11.5d,
            1.11m,
            "one",
            u1,
            dt1,
            new DateOnly(2026, 1, 2),
            new TimeOnly(2, 3, 4),
            TimeSpan.FromSeconds(20),
            b1
        );

        // Phase C: all-null arrays across all 14 scalar columns.
        await RunScalarUpdateAsync(
            source,
            schema.Name,
            ids,
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null],
            [null, null, null]
        );

        for (var id = 1; id <= 3; id++)
        {
            await AssertScalarRowAsync(source, schema.Name, id, isNullExpected: true);
        }
    }

    [Test]
    public async Task TypeTrapsByteSbyteCharAndDateTimeAllNullAreObservedEmpirically()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TABLE traps (
                id integer PRIMARY KEY,
                b smallint NULL,
                sb smallint NULL,
                ch_char character(1) NULL,
                ch_text text NULL,
                dt_utc timestamp with time zone NULL,
                dt_local timestamp without time zone NULL
            );
            INSERT INTO traps (id) VALUES (1), (2);
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var ids = new[] { 1, 2 };

        // Trap 1a: NpgsqlParameter<byte[]> maps to scalar bytea, NOT smallint[], so unnest into smallint fails.
        var byteArrayProbe = await ProbeAsync(async () =>
        {
            await using var cmd = source.CreateCommand(
                $"UPDATE {schema.Name}.traps AS t SET b = v.b FROM unnest($1, $2) AS v(id, b) WHERE t.id = v.id"
            );
            cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
            cmd.Parameters.Add(new NpgsqlParameter<byte[]> { TypedValue = [1, 2] });
            await cmd.ExecuteNonQueryAsync();
        });
        Console.WriteLine(
            $"SPIKE_PROBE byte[]->unnest: ok={byteArrayProbe.Succeeded}, ex={byteArrayProbe.ExceptionType}, msg={byteArrayProbe.Message}"
        );
        await Assert.That(byteArrayProbe.Succeeded).IsFalse();

        // Trap 1b: Widening byte/sbyte to short[] and short?[] works cleanly on smallint (including all-null).
        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.traps AS t SET b = v.b, sb = v.sb FROM unnest($1, $2, $3) AS v(id, b, sb) WHERE t.id = v.id",
            cmd =>
            {
                cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
                cmd.Parameters.Add(new NpgsqlParameter<short?[]> { TypedValue = [250, null] });
                cmd.Parameters.Add(
                    new NpgsqlParameter<short?[]> { TypedValue = [(short)-42, (short)127] }
                );
            }
        );

        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.traps AS t SET b = v.b, sb = v.sb FROM unnest($1, $2, $3) AS v(id, b, sb) WHERE t.id = v.id",
            cmd =>
            {
                cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
                cmd.Parameters.Add(new NpgsqlParameter<short?[]> { TypedValue = [null, null] });
                cmd.Parameters.Add(new NpgsqlParameter<short?[]> { TypedValue = [null, null] });
            }
        );

        // Trap 2: Probe char[] / char?[] vs string?[] on text and char(1).
        var charArrayProbe = await ProbeAsync(async () =>
        {
            await using var cmd = source.CreateCommand(
                $"UPDATE {schema.Name}.traps AS t SET ch_text = v.ch FROM unnest($1, $2) AS v(id, ch) WHERE t.id = v.id"
            );
            cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
            cmd.Parameters.Add(new NpgsqlParameter<char[]> { TypedValue = ['A', 'Z'] });
            await cmd.ExecuteNonQueryAsync();
        });
        Console.WriteLine(
            $"SPIKE_PROBE char[]->unnest: ok={charArrayProbe.Succeeded}, ex={charArrayProbe.ExceptionType}, msg={charArrayProbe.Message}"
        );

        var charNullableProbe = await ProbeAsync(async () =>
        {
            await using var cmd = source.CreateCommand(
                $"UPDATE {schema.Name}.traps AS t SET ch_text = v.ch FROM unnest($1, $2) AS v(id, ch) WHERE t.id = v.id"
            );
            cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
            cmd.Parameters.Add(new NpgsqlParameter<char?[]> { TypedValue = ['A', null] });
            await cmd.ExecuteNonQueryAsync();
        });
        Console.WriteLine(
            $"SPIKE_PROBE char?[]->unnest: ok={charNullableProbe.Succeeded}, ex={charNullableProbe.ExceptionType}, msg={charNullableProbe.Message}"
        );

        // string?[] representation for char/char? always works on both char(1) and text.
        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.traps AS t SET ch_char = v.c1, ch_text = v.c2 FROM unnest($1, $2, $3) AS v(id, c1, c2) WHERE t.id = v.id",
            cmd =>
            {
                cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
                cmd.Parameters.Add(new NpgsqlParameter<string?[]> { TypedValue = ["X", null] });
                cmd.Parameters.Add(new NpgsqlParameter<string?[]> { TypedValue = ["Y", "Z"] });
            }
        );

        // Trap 3: DateTime/DateTime? non-null + bare all-null vs explicit NpgsqlDbType all-null.
        var dtUtc = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var dtLocal = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Unspecified);

        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.traps AS t SET dt_utc = v.u, dt_local = v.l FROM unnest($1, $2, $3) AS v(id, u, l) WHERE t.id = v.id",
            cmd =>
            {
                cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
                cmd.Parameters.Add(new NpgsqlParameter<DateTime[]> { TypedValue = [dtUtc, dtUtc] });
                cmd.Parameters.Add(
                    new NpgsqlParameter<DateTime[]> { TypedValue = [dtLocal, dtLocal] }
                );
            }
        );

        var bareAllNullDtProbe = await ProbeAsync(async () =>
        {
            await using var cmd = source.CreateCommand(
                $"UPDATE {schema.Name}.traps AS t SET dt_utc = v.u, dt_local = v.l FROM unnest($1, $2, $3) AS v(id, u, l) WHERE t.id = v.id"
            );
            cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
            cmd.Parameters.Add(new NpgsqlParameter<DateTime?[]> { TypedValue = [null, null] });
            cmd.Parameters.Add(new NpgsqlParameter<DateTime?[]> { TypedValue = [null, null] });
            await cmd.ExecuteNonQueryAsync();
        });
        Console.WriteLine(
            $"SPIKE_PROBE DateTime?[]_all_null_bare: ok={bareAllNullDtProbe.Succeeded}, ex={bareAllNullDtProbe.ExceptionType}, msg={bareAllNullDtProbe.Message}"
        );

        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.traps AS t SET dt_utc = v.u, dt_local = v.l FROM unnest($1, $2, $3) AS v(id, u, l) WHERE t.id = v.id",
            cmd =>
            {
                cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
                cmd.Parameters.Add(
                    new NpgsqlParameter<DateTime?[]>
                    {
                        TypedValue = [null, null],
                        NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.TimestampTz,
                    }
                );
                cmd.Parameters.Add(
                    new NpgsqlParameter<DateTime?[]>
                    {
                        TypedValue = [null, null],
                        NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Timestamp,
                    }
                );
            }
        );

        await using var check = source.CreateCommand(
            $"SELECT dt_utc IS NULL, dt_local IS NULL FROM {schema.Name}.traps ORDER BY id"
        );
        await using var reader = await check.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            await Assert.That(reader.GetBoolean(0)).IsTrue();
            await Assert.That(reader.GetBoolean(1)).IsTrue();
        }
    }

    [Test]
    public async Task ConvertersTypedIdsAndEnumsRoundTripIncludingNativePostgresEnums()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TYPE mood AS ENUM ('Happy', 'Sad');
            CREATE TYPE "OrderStatus" AS ENUM ('Draft', 'Placed');
            CREATE TABLE entities (
                id uuid PRIMARY KEY,
                number text NOT NULL,
                customer_id uuid NULL,
                priority integer NULL,
                permissions integer NULL,
                status_text text NULL,
                mood __SCHEMA__.mood NULL,
                pg_status __SCHEMA__."OrderStatus" NULL
            );
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var id1 = OrderId.From(Guid.NewGuid());
        var id2 = OrderId.From(Guid.NewGuid());
        var cust1 = CustomerId.From(Guid.NewGuid());
        var num1 = OrderNumber.From("ORD-001");
        var num2 = OrderNumber.From("ORD-002");

        await ExecuteAsync(
            source,
            $"INSERT INTO {schema.Name}.entities (id, number) VALUES ($1, 'init-1'), ($2, 'init-2')",
            cmd =>
            {
                cmd.Parameters.Add(
                    new NpgsqlParameter<Guid> { TypedValue = OrderIdConverter.ToProvider(id1) }
                );
                cmd.Parameters.Add(
                    new NpgsqlParameter<Guid> { TypedValue = OrderIdConverter.ToProvider(id2) }
                );
            }
        );

        // Update converters, typed IDs, int/flags/text enums, and native PG enums (via text[] + SQL cast).
        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.entities AS t SET number = v.number, customer_id = v.customer_id, "
                + "priority = v.priority, permissions = v.permissions, status_text = v.status_text, "
                + $"mood = v.mood::{schema.Name}.mood, pg_status = v.pg_status::{schema.Name}.\"OrderStatus\" "
                + "FROM unnest($1, $2, $3, $4, $5, $6, $7, $8) "
                + "AS v(id, number, customer_id, priority, permissions, status_text, mood, pg_status) "
                + "WHERE t.id = v.id",
            cmd =>
            {
                cmd.Parameters.Add(
                    new NpgsqlParameter<Guid[]>
                    {
                        TypedValue =
                        [
                            OrderIdConverter.ToProvider(id1),
                            OrderIdConverter.ToProvider(id2),
                        ],
                    }
                );
                cmd.Parameters.Add(
                    new NpgsqlParameter<string[]>
                    {
                        TypedValue =
                        [
                            OrderNumberConverter.ToProvider(num1),
                            OrderNumberConverter.ToProvider(num2),
                        ],
                    }
                );
                cmd.Parameters.Add(
                    new NpgsqlParameter<Guid?[]>
                    {
                        TypedValue = [CustomerIdConverter.ToProvider(cust1), null],
                    }
                );
                cmd.Parameters.Add(
                    new NpgsqlParameter<int?[]> { TypedValue = [(int)SpikePriority.High, null] }
                );
                cmd.Parameters.Add(
                    new NpgsqlParameter<int?[]>
                    {
                        TypedValue = [(int)(SpikePermissions.Read | SpikePermissions.Write), null],
                    }
                );
                cmd.Parameters.Add(
                    new NpgsqlParameter<string?[]> { TypedValue = ["placed", null] }
                );
                cmd.Parameters.Add(new NpgsqlParameter<string?[]> { TypedValue = ["Happy", null] });
                cmd.Parameters.Add(
                    new NpgsqlParameter<string?[]> { TypedValue = ["Placed", "Draft"] }
                );
            }
        );

        await using (
            var read = source.CreateCommand(
                $"SELECT number, customer_id, priority, permissions, status_text, mood::text, pg_status::text FROM {schema.Name}.entities ORDER BY number"
            )
        )
        await using (var reader = await read.ExecuteReaderAsync())
        {
            await Assert.That(await reader.ReadAsync()).IsTrue();
            await Assert
                .That(OrderNumberConverter.FromProvider(reader.GetString(0)))
                .IsEqualTo(num1);
            await Assert.That(CustomerIdConverter.FromProvider(reader.GetGuid(1))).IsEqualTo(cust1);
            await Assert.That((SpikePriority)reader.GetInt32(2)).IsEqualTo(SpikePriority.High);
            await Assert
                .That((SpikePermissions)reader.GetInt32(3))
                .IsEqualTo(SpikePermissions.Read | SpikePermissions.Write);
            await Assert.That(reader.GetString(4)).IsEqualTo("placed");
            await Assert.That(reader.GetString(5)).IsEqualTo("Happy");
            await Assert.That(reader.GetString(6)).IsEqualTo("Placed");

            await Assert.That(await reader.ReadAsync()).IsTrue();
            await Assert
                .That(OrderNumberConverter.FromProvider(reader.GetString(0)))
                .IsEqualTo(num2);
            await Assert.That(reader.IsDBNull(1)).IsTrue();
            await Assert.That(reader.IsDBNull(2)).IsTrue();
            await Assert.That(reader.IsDBNull(3)).IsTrue();
            await Assert.That(reader.IsDBNull(4)).IsTrue();
            await Assert.That(reader.IsDBNull(5)).IsTrue();
            await Assert.That(reader.GetString(6)).IsEqualTo("Draft");
        }

        // All-null on native PG enum columns using text[] + SQL cast also works cleanly.
        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.entities AS t SET mood = v.mood::{schema.Name}.mood, pg_status = v.pg_status::{schema.Name}.\"OrderStatus\" "
                + "FROM unnest($1, $2, $3) AS v(id, mood, pg_status) WHERE t.id = v.id",
            cmd =>
            {
                cmd.Parameters.Add(
                    new NpgsqlParameter<Guid[]> { TypedValue = [id1.Value, id2.Value] }
                );
                cmd.Parameters.Add(new NpgsqlParameter<string?[]> { TypedValue = [null, null] });
                cmd.Parameters.Add(new NpgsqlParameter<string?[]> { TypedValue = [null, null] });
            }
        );

        // Probe binding DataTypeName = "{schema}.mood[]" without SQL cast on slim+arrays (without MapEnum).
        var enumArrayDataTypeProbe = await ProbeAsync(async () =>
        {
            await using var cmd = source.CreateCommand(
                $"UPDATE {schema.Name}.entities AS t SET mood = v.mood FROM unnest($1, $2) AS v(id, mood) WHERE t.id = v.id"
            );
            cmd.Parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = [id1.Value, id2.Value] });
            cmd.Parameters.Add(
                new NpgsqlParameter<string?[]>
                {
                    TypedValue = ["Sad", "Happy"],
                    DataTypeName = $"{schema.Name}.mood[]",
                }
            );
            await cmd.ExecuteNonQueryAsync();
        });
        Console.WriteLine(
            $"SPIKE_PROBE string?[]_DataTypeName_enum[]: ok={enumArrayDataTypeProbe.Succeeded}, ex={enumArrayDataTypeProbe.ExceptionType}, msg={enumArrayDataTypeProbe.Message}"
        );
    }

    [Test]
    public async Task JsonbColumnRoundTripsWithoutEnableDynamicJson()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TABLE docs (
                id integer PRIMARY KEY,
                doc jsonb NULL
            );
            INSERT INTO docs (id) VALUES (1), (2);
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var ids = new[] { 1, 2 };

        // Variant A: NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Jsonb on string?[] (no SQL cast).
        var dbTypeProbe = await ProbeAsync(async () =>
        {
            await ExecuteAsync(
                source,
                $"UPDATE {schema.Name}.docs AS t SET doc = v.doc FROM unnest($1, $2) AS v(id, doc) WHERE t.id = v.id",
                cmd =>
                {
                    cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
                    cmd.Parameters.Add(
                        new NpgsqlParameter<string?[]>
                        {
                            TypedValue = ["{\"k\":\"a\",\"n\":1}", null],
                            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Jsonb,
                        }
                    );
                }
            );
        });
        Console.WriteLine(
            $"SPIKE_PROBE jsonb_NpgsqlDbType: ok={dbTypeProbe.Succeeded}, ex={dbTypeProbe.ExceptionType}, msg={dbTypeProbe.Message}"
        );

        // Variant B: DataTypeName = "jsonb[]" on string?[] (matching NpgsqlParameterBinder style, no SQL cast).
        var dataTypeNameProbe = await ProbeAsync(async () =>
        {
            await ExecuteAsync(
                source,
                $"UPDATE {schema.Name}.docs AS t SET doc = v.doc FROM unnest($1, $2) AS v(id, doc) WHERE t.id = v.id",
                cmd =>
                {
                    cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
                    cmd.Parameters.Add(
                        new NpgsqlParameter<string?[]>
                        {
                            TypedValue = ["{\"k\":\"b\",\"n\":2}", "{\"k\":\"c\",\"n\":3}"],
                            DataTypeName = "jsonb[]",
                        }
                    );
                }
            );
        });
        Console.WriteLine(
            $"SPIKE_PROBE jsonb_DataTypeName: ok={dataTypeNameProbe.Succeeded}, ex={dataTypeNameProbe.ExceptionType}, msg={dataTypeNameProbe.Message}"
        );

        // Variant C: string?[] (text[]) + SQL v.doc::jsonb (works non-null, mixed-null, all-null).
        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.docs AS t SET doc = v.doc::jsonb FROM unnest($1, $2) AS v(id, doc) WHERE t.id = v.id",
            cmd =>
            {
                cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
                cmd.Parameters.Add(
                    new NpgsqlParameter<string?[]>
                    {
                        TypedValue = ["{\"k\":\"cast-1\",\"n\":10}", null],
                    }
                );
            }
        );

        await using (
            var read = source.CreateCommand(
                $"SELECT doc->>'k', doc IS NULL FROM {schema.Name}.docs ORDER BY id"
            )
        )
        await using (var reader = await read.ExecuteReaderAsync())
        {
            await Assert.That(await reader.ReadAsync()).IsTrue();
            await Assert.That(reader.GetString(0)).IsEqualTo("cast-1");
            await Assert.That(reader.GetBoolean(1)).IsFalse();

            await Assert.That(await reader.ReadAsync()).IsTrue();
            await Assert.That(reader.GetBoolean(1)).IsTrue();
        }

        await ExecuteAsync(
            source,
            $"UPDATE {schema.Name}.docs AS t SET doc = v.doc::jsonb FROM unnest($1, $2) AS v(id, doc) WHERE t.id = v.id",
            cmd =>
            {
                cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
                cmd.Parameters.Add(new NpgsqlParameter<string?[]> { TypedValue = [null, null] });
            }
        );
    }

    [Test]
    public async Task ArrayPoolSliceBindingProbeAndUnsupportedTypesFailAsExpected()
    {
        await using var schema = await SpikeSchema.CreateAsync(
            database,
            """
            CREATE TABLE pool_probe (
                id integer PRIMARY KEY,
                val text NULL,
                tags text[] NULL
            );
            INSERT INTO pool_probe (id, val, tags) VALUES (1, 'init', ARRAY['t1']), (2, 'init', ARRAY['t2']);
            """
        );
        await using var source = schema.OpenSlimWithArrays();

        var rentedIds = ArrayPool<int>.Shared.Rent(16);
        var rentedVals = ArrayPool<string?>.Shared.Rent(16);

        try
        {
            rentedIds[0] = 1;
            rentedIds[1] = 2;
            rentedVals[0] = "pooled-1";
            rentedVals[1] = "pooled-2";

            var arraySegmentProbe = await ProbeAsync(async () =>
            {
                await ExecuteAsync(
                    source,
                    $"UPDATE {schema.Name}.pool_probe AS t SET val = v.val FROM unnest($1, $2) AS v(id, val) WHERE t.id = v.id",
                    cmd =>
                    {
                        cmd.Parameters.Add(
                            new NpgsqlParameter<ArraySegment<int>>
                            {
                                TypedValue = new ArraySegment<int>(rentedIds, 0, 2),
                            }
                        );
                        cmd.Parameters.Add(
                            new NpgsqlParameter<ArraySegment<string?>>
                            {
                                TypedValue = new ArraySegment<string?>(rentedVals, 0, 2),
                            }
                        );
                    }
                );
            });
            Console.WriteLine(
                $"SPIKE_PROBE ArraySegment<T>: ok={arraySegmentProbe.Succeeded}, ex={arraySegmentProbe.ExceptionType}, msg={arraySegmentProbe.Message}"
            );

            var readOnlyMemoryProbe = await ProbeAsync(async () =>
            {
                await ExecuteAsync(
                    source,
                    $"UPDATE {schema.Name}.pool_probe AS t SET val = v.val FROM unnest($1, $2) AS v(id, val) WHERE t.id = v.id",
                    cmd =>
                    {
                        cmd.Parameters.Add(
                            new NpgsqlParameter<ReadOnlyMemory<int>>
                            {
                                TypedValue = new ReadOnlyMemory<int>(rentedIds, 0, 2),
                            }
                        );
                        cmd.Parameters.Add(
                            new NpgsqlParameter<ReadOnlyMemory<string?>>
                            {
                                TypedValue = new ReadOnlyMemory<string?>(rentedVals, 0, 2),
                            }
                        );
                    }
                );
            });
            Console.WriteLine(
                $"SPIKE_PROBE ReadOnlyMemory<T>: ok={readOnlyMemoryProbe.Succeeded}, ex={readOnlyMemoryProbe.ExceptionType}, msg={readOnlyMemoryProbe.Message}"
            );
        }
        finally
        {
            Array.Clear(rentedVals, 0, 2);
            ArrayPool<int>.Shared.Return(rentedIds);
            ArrayPool<string?>.Shared.Return(rentedVals);
        }

        // PostgreSQL array column (text[]): unnest() flattens multidimensional PG arrays to scalars
        // and jagged C# arrays cannot map cleanly; updating a PG array column via unnest fails.
        var arrayColumnProbe = await ProbeAsync(async () =>
        {
            await ExecuteAsync(
                source,
                $"UPDATE {schema.Name}.pool_probe AS t SET tags = v.tags FROM unnest($1, $2) AS v(id, tags) WHERE t.id = v.id",
                cmd =>
                {
                    cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = [1, 2] });
                    cmd.Parameters.Add(
                        new NpgsqlParameter<string[,]>
                        {
                            TypedValue = new string[,]
                            {
                                { "a", "b" },
                                { "c", "d" },
                            },
                        }
                    );
                }
            );
        });
        Console.WriteLine(
            $"SPIKE_PROBE pg_array_column(string[,]): ok={arrayColumnProbe.Succeeded}, ex={arrayColumnProbe.ExceptionType}, msg={arrayColumnProbe.Message}"
        );
        await Assert.That(arrayColumnProbe.Succeeded).IsFalse();

        // Slim data source WITHOUT EnableArrays() refuses array parameters cleanly.
        await using var noArraysSource = new NpgsqlSlimDataSourceBuilder(
            database.ConnectionString
        ).Build();
        var noEnableArraysProbe = await ProbeAsync(async () =>
        {
            await ExecuteAsync(
                noArraysSource,
                $"UPDATE {schema.Name}.pool_probe AS t SET val = v.val FROM unnest($1, $2) AS v(id, val) WHERE t.id = v.id",
                cmd =>
                {
                    cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = [1, 2] });
                    cmd.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = ["x", "y"] });
                }
            );
        });
        Console.WriteLine(
            $"SPIKE_PROBE slim_without_EnableArrays: ok={noEnableArraysProbe.Succeeded}, ex={noEnableArraysProbe.ExceptionType}, msg={noEnableArraysProbe.Message}"
        );
        await Assert.That(noEnableArraysProbe.Succeeded).IsFalse();
    }

    private static async Task ExecuteCounterBatchAsync(
        NpgsqlDataSource source,
        string schemaName,
        IReadOnlyList<CounterRow> rows,
        int? injectNullExpectedOnIndex,
        bool reverseReturningOrder = false
    )
    {
        var count = rows.Count;
        var ids = new Guid[count];
        var notes = new string?[count];
        var nextVersions = new int[count];
        var expectedVersions = new int[count];
        var nextNullableVersions = new long?[count];
        var expectedNullableVersions = new long?[count];

        for (var i = 0; i < count; i++)
        {
            ids[i] = rows[i].Id;
            notes[i] = rows[i].Notes;
            nextVersions[i] = checked(rows[i].Version + 1);
            expectedVersions[i] = rows[i].Version;
            nextNullableVersions[i] = rows[i].NullableVersion is { } current ? current + 1L : 1L;
            expectedNullableVersions[i] =
                injectNullExpectedOnIndex == i ? null : rows[i].NullableVersion;
        }

        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var sql = reverseReturningOrder
            ? $"WITH updated AS ("
                + $"UPDATE {schemaName}.rows AS t SET notes = v.notes, version = v.next_version, nullable_version = v.next_nullable_version "
                + "FROM unnest($1, $2, $3, $4, $5, $6) WITH ORDINALITY "
                + "AS v(id, notes, next_version, expected_version, next_nullable_version, expected_nullable_version, ord) "
                + "WHERE t.id = v.id AND t.version = v.expected_version AND t.nullable_version = v.expected_nullable_version "
                + "RETURNING v.ord) SELECT ord FROM updated ORDER BY ord DESC"
            : $"UPDATE {schemaName}.rows AS t SET notes = v.notes, version = v.next_version, nullable_version = v.next_nullable_version "
                + "FROM unnest($1, $2, $3, $4, $5, $6) WITH ORDINALITY "
                + "AS v(id, notes, next_version, expected_version, next_nullable_version, expected_nullable_version, ord) "
                + "WHERE t.id = v.id AND t.version = v.expected_version AND t.nullable_version = v.expected_nullable_version "
                + "RETURNING v.ord";

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = ids });
        command.Parameters.Add(new NpgsqlParameter<string?[]> { TypedValue = notes });
        command.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = nextVersions });
        command.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = expectedVersions });
        command.Parameters.Add(new NpgsqlParameter<long?[]> { TypedValue = nextNullableVersions });
        command.Parameters.Add(
            new NpgsqlParameter<long?[]> { TypedValue = expectedNullableVersions }
        );

        var matched = ArrayPool<byte>.Shared.Rent(count);
        Array.Clear(matched, 0, count);

        try
        {
            var matchedCount = 0;
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    var index = checked((int)(reader.GetInt64(0) - 1L));
                    matched[index] = 1;
                    matchedCount++;
                }
            }

            if (matchedCount < count)
            {
                var firstMissed = Array.IndexOf(matched, (byte)0, 0, count);
                await transaction.RollbackAsync();

                throw new StaleObjectStateException(typeof(CounterRow), rows[firstMissed].Id);
            }

            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(matched);
        }

        for (var i = 0; i < count; i++)
        {
            rows[i].Version = nextVersions[i];
            rows[i].NullableVersion = nextNullableVersions[i];
        }
    }

    private static async Task ExecuteXminBatchAsync(
        NpgsqlDataSource source,
        string schemaName,
        IReadOnlyList<XminRow> rows,
        Func<uint, uint> convert
    )
    {
        var count = rows.Count;
        var ids = new Guid[count];
        var bodies = new string[count];
        var expectedXmins = new uint[count];

        for (var i = 0; i < count; i++)
        {
            ids[i] = rows[i].Id;
            bodies[i] = rows[i].Body;
            expectedXmins[i] = rows[i].Version;
        }

        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        var sql =
            $"WITH updated AS ("
            + $"UPDATE {schemaName}.stamped AS t SET body = v.body "
            + "FROM unnest($1, $2, $3) WITH ORDINALITY AS v(id, body, expected_xmin, ord) "
            + "WHERE t.id = v.id AND t.xmin = v.expected_xmin "
            + "RETURNING v.ord, t.xmin) SELECT ord, xmin FROM updated ORDER BY ord DESC";

        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = ids });
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = bodies });
        command.Parameters.Add(
            new NpgsqlParameter<uint[]> { TypedValue = expectedXmins, DataTypeName = "xid[]" }
        );

        var matched = ArrayPool<byte>.Shared.Rent(count);
        var returnedXmins = ArrayPool<uint>.Shared.Rent(count);
        Array.Clear(matched, 0, count);

        try
        {
            var matchedCount = 0;
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    var index = checked((int)(reader.GetInt64(0) - 1L));
                    var returned = reader.GetFieldValue<uint>(1);
                    returnedXmins[index] = convert(returned);
                    matched[index] = 1;
                    matchedCount++;
                }
            }

            if (matchedCount < count)
            {
                var firstMissed = Array.IndexOf(matched, (byte)0, 0, count);
                await transaction.RollbackAsync();

                throw new StaleObjectStateException(typeof(XminRow), rows[firstMissed].Id);
            }

            await transaction.CommitAsync();

            for (var i = 0; i < count; i++)
            {
                rows[i].Version = returnedXmins[i];
            }
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(matched);
            ArrayPool<uint>.Shared.Return(returnedXmins);
        }
    }

    private static async Task UpdateTenantDocsAsync(
        NpgsqlDataSource source,
        string schemaName,
        Guid tenantId,
        string[] regions,
        int[] seqs,
        string[] bodies,
        int[] expectedVersions
    )
    {
        var count = regions.Length;
        var nextVersions = new int[count];
        for (var i = 0; i < count; i++)
        {
            nextVersions[i] = expectedVersions[i] + 1;
        }

        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand(
            $"UPDATE {schemaName}.tenant_docs AS t SET body = v.body, version = v.next_version "
                + "FROM unnest($1, $2, $3, $4, $5) WITH ORDINALITY "
                + "AS v(region, seq, body, next_version, expected_version, ord) "
                + "WHERE t.tenant_id = $6 AND t.region = v.region AND t.seq = v.seq AND t.version = v.expected_version "
                + "RETURNING v.ord",
            connection,
            transaction
        );

        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = regions });
        command.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = seqs });
        command.Parameters.Add(new NpgsqlParameter<string[]> { TypedValue = bodies });
        command.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = nextVersions });
        command.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = expectedVersions });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantId });

        var matched = new bool[count];
        var matchedCount = 0;

        try
        {
            await using (var reader = await command.ExecuteReaderAsync())
            {
                while (await reader.ReadAsync())
                {
                    matched[checked((int)(reader.GetInt64(0) - 1L))] = true;
                    matchedCount++;
                }
            }

            if (matchedCount < count)
            {
                var missed = Array.IndexOf(matched, false);
                await transaction.RollbackAsync();

                throw new StaleObjectStateException(
                    typeof(object),
                    $"{regions[missed]}:{seqs[missed].ToString(CultureInfo.InvariantCulture)}"
                );
            }

            await transaction.CommitAsync();
        }
        catch
        {
            await transaction.RollbackAsync();
            throw;
        }
    }

    private static async Task RunScalarUpdateAsync(
        NpgsqlDataSource source,
        string schemaName,
        int[] ids,
        bool?[] cBool,
        short?[] cSmallint,
        int?[] cInt,
        long?[] cBigint,
        float?[] cReal,
        double?[] cDouble,
        decimal?[] cNumeric,
        string?[] cText,
        Guid?[] cUuid,
        DateTimeOffset?[] cTstz,
        DateOnly?[] cDate,
        TimeOnly?[] cTime,
        TimeSpan?[] cInterval,
        byte[]?[] cBytea
    )
    {
        await ExecuteAsync(
            source,
            $"UPDATE {schemaName}.scalars AS t SET "
                + "c_bool = v.c_bool, c_smallint = v.c_smallint, c_int = v.c_int, c_bigint = v.c_bigint, "
                + "c_real = v.c_real, c_double = v.c_double, c_numeric = v.c_numeric, c_text = v.c_text, "
                + "c_uuid = v.c_uuid, c_tstz = v.c_tstz, c_date = v.c_date, c_time = v.c_time, "
                + "c_interval = v.c_interval, c_bytea = v.c_bytea "
                + "FROM unnest($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15) "
                + "AS v(id, c_bool, c_smallint, c_int, c_bigint, c_real, c_double, c_numeric, c_text, c_uuid, c_tstz, c_date, c_time, c_interval, c_bytea) "
                + "WHERE t.id = v.id",
            cmd =>
            {
                cmd.Parameters.Add(new NpgsqlParameter<int[]> { TypedValue = ids });
                cmd.Parameters.Add(new NpgsqlParameter<bool?[]> { TypedValue = cBool });
                cmd.Parameters.Add(new NpgsqlParameter<short?[]> { TypedValue = cSmallint });
                cmd.Parameters.Add(new NpgsqlParameter<int?[]> { TypedValue = cInt });
                cmd.Parameters.Add(new NpgsqlParameter<long?[]> { TypedValue = cBigint });
                cmd.Parameters.Add(new NpgsqlParameter<float?[]> { TypedValue = cReal });
                cmd.Parameters.Add(new NpgsqlParameter<double?[]> { TypedValue = cDouble });
                cmd.Parameters.Add(new NpgsqlParameter<decimal?[]> { TypedValue = cNumeric });
                cmd.Parameters.Add(new NpgsqlParameter<string?[]> { TypedValue = cText });
                cmd.Parameters.Add(new NpgsqlParameter<Guid?[]> { TypedValue = cUuid });
                cmd.Parameters.Add(new NpgsqlParameter<DateTimeOffset?[]> { TypedValue = cTstz });
                cmd.Parameters.Add(new NpgsqlParameter<DateOnly?[]> { TypedValue = cDate });
                cmd.Parameters.Add(new NpgsqlParameter<TimeOnly?[]> { TypedValue = cTime });
                cmd.Parameters.Add(new NpgsqlParameter<TimeSpan?[]> { TypedValue = cInterval });
                cmd.Parameters.Add(new NpgsqlParameter<byte[]?[]> { TypedValue = cBytea });
            }
        );
    }

    private static async Task AssertScalarRowAsync(
        NpgsqlDataSource source,
        string schemaName,
        int id,
        bool isNullExpected,
        bool expectedBool = false,
        short expectedSmallint = 0,
        int expectedInt = 0,
        long expectedBigint = 0,
        float expectedReal = 0,
        double expectedDouble = 0,
        decimal expectedNumeric = 0,
        string expectedText = "",
        Guid expectedUuid = default,
        DateTimeOffset expectedTstz = default,
        DateOnly expectedDate = default,
        TimeOnly expectedTime = default,
        TimeSpan expectedInterval = default,
        byte[]? expectedBytea = null
    )
    {
        await using var cmd = source.CreateCommand(
            $"SELECT c_bool, c_smallint, c_int, c_bigint, c_real, c_double, c_numeric, c_text, c_uuid, c_tstz, c_date, c_time, c_interval, c_bytea "
                + $"FROM {schemaName}.scalars WHERE id = $1"
        );
        cmd.Parameters.Add(new NpgsqlParameter<int> { TypedValue = id });

        await using var reader = await cmd.ExecuteReaderAsync();
        await Assert.That(await reader.ReadAsync()).IsTrue();

        if (isNullExpected)
        {
            for (var ordinal = 0; ordinal < 14; ordinal++)
            {
                await Assert.That(reader.IsDBNull(ordinal)).IsTrue();
            }

            return;
        }

        await Assert.That(reader.GetBoolean(0)).IsEqualTo(expectedBool);
        await Assert.That(reader.GetInt16(1)).IsEqualTo(expectedSmallint);
        await Assert.That(reader.GetInt32(2)).IsEqualTo(expectedInt);
        await Assert.That(reader.GetInt64(3)).IsEqualTo(expectedBigint);
        await Assert.That(reader.GetFloat(4)).IsEqualTo(expectedReal);
        await Assert.That(reader.GetDouble(5)).IsEqualTo(expectedDouble);
        await Assert.That(reader.GetDecimal(6)).IsEqualTo(expectedNumeric);
        await Assert.That(reader.GetString(7)).IsEqualTo(expectedText);
        await Assert.That(reader.GetGuid(8)).IsEqualTo(expectedUuid);
        await Assert.That(reader.GetFieldValue<DateTimeOffset>(9)).IsEqualTo(expectedTstz);
        await Assert.That(reader.GetFieldValue<DateOnly>(10)).IsEqualTo(expectedDate);
        await Assert.That(reader.GetFieldValue<TimeOnly>(11)).IsEqualTo(expectedTime);
        await Assert.That(reader.GetFieldValue<TimeSpan>(12)).IsEqualTo(expectedInterval);
        await Assert
            .That(
                System.MemoryExtensions.SequenceEqual(
                    reader.GetFieldValue<byte[]>(13).AsSpan(),
                    expectedBytea ?? []
                )
            )
            .IsTrue();
    }

    private static async Task<(
        string? Notes,
        int Version,
        long? NullableVersion
    )> ReadCounterStateAsync(NpgsqlDataSource source, string schemaName, Guid id)
    {
        await using var cmd = source.CreateCommand(
            $"SELECT notes, version, nullable_version FROM {schemaName}.rows WHERE id = $1"
        );
        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        await using var reader = await cmd.ExecuteReaderAsync();
        await Assert.That(await reader.ReadAsync()).IsTrue();

        return (
            reader.IsDBNull(0) ? null : reader.GetString(0),
            reader.GetInt32(1),
            reader.IsDBNull(2) ? null : reader.GetInt64(2)
        );
    }

    private static async Task<(string Body, uint Xmin)> ReadXminStateAsync(
        NpgsqlDataSource source,
        string schemaName,
        Guid id
    )
    {
        await using var cmd = source.CreateCommand(
            $"SELECT body, xmin FROM {schemaName}.stamped WHERE id = $1"
        );
        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        await using var reader = await cmd.ExecuteReaderAsync();
        await Assert.That(await reader.ReadAsync()).IsTrue();

        return (reader.GetString(0), reader.GetFieldValue<uint>(1));
    }

    private static async Task<string> ScalarTextAsync(
        NpgsqlDataSource source,
        string schemaName,
        Guid tenantId,
        string region,
        int seq
    )
    {
        await using var cmd = source.CreateCommand(
            $"SELECT body FROM {schemaName}.tenant_docs WHERE tenant_id = $1 AND region = $2 AND seq = $3"
        );
        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantId });
        cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = region });
        cmd.Parameters.Add(new NpgsqlParameter<int> { TypedValue = seq });

        return (string)(await cmd.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(
        NpgsqlDataSource source,
        string sql,
        Action<NpgsqlCommand> bind
    )
    {
        await using var cmd = source.CreateCommand(sql);
        bind(cmd);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<ProbeResult> ProbeAsync(Func<Task> action)
    {
        try
        {
            await action();

            return new ProbeResult(true, null, null);
        }
        catch (Exception ex)
        {
            return new ProbeResult(false, ex.GetType().FullName, ex.Message);
        }
    }

    private readonly record struct ProbeResult(
        bool Succeeded,
        string? ExceptionType,
        string? Message
    );

    private sealed class SpikeSchema : IAsyncDisposable
    {
        private readonly ScenarioDatabase _database;

        private SpikeSchema(ScenarioDatabase database, string name)
        {
            _database = database;
            Name = name;
        }

        public string Name { get; }

        public static async Task<SpikeSchema> CreateAsync(ScenarioDatabase database, string bodyDdl)
        {
            var schema = new SpikeSchema(database, $"spike_unnest_{Guid.NewGuid():N}");
            var qualified = bodyDdl.Replace("__SCHEMA__", schema.Name, StringComparison.Ordinal);

            await using var cmd = database.DataSource.CreateCommand(
                $"CREATE SCHEMA {schema.Name};\nSET search_path TO {schema.Name};\n{qualified}"
            );

            await cmd.ExecuteNonQueryAsync();

            return schema;
        }

        public NpgsqlDataSource OpenSlimWithArrays() =>
            new NpgsqlSlimDataSourceBuilder(_database.ConnectionString).EnableArrays().Build();

        public async ValueTask DisposeAsync()
        {
            await using var cmd = _database.DataSource.CreateCommand(
                $"DROP SCHEMA IF EXISTS {Name} CASCADE"
            );

            await cmd.ExecuteNonQueryAsync();
        }
    }
}
