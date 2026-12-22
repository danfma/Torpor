using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Npgsql;
using Torpor.Diagnostics;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Jsonb;

/// <summary>
/// Live PostgreSQL scenarios for generated <c>jsonb</c> criteria descriptors (ADR-0037, Slice 4),
/// running on a plain <see cref="NpgsqlSlimDataSourceBuilder"/> with neither
/// <c>EnableDynamicJson()</c> nor <c>EnableArrays()</c>. Inherited by JIT integration and Native
/// AOT test suites via <c>[InheritsTests]</c>.
/// </summary>
public abstract class JsonbCriteriaScenarios(ScenarioDatabase database)
{
    private const string SchemaDdl = """
        CREATE TABLE IF NOT EXISTS jsonb_criteria_orders (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            code text NOT NULL,
            payload jsonb NULL,
            meta jsonb NULL
        );

        CREATE INDEX IF NOT EXISTS ix_jco_payload_gin
            ON jsonb_criteria_orders USING gin (payload jsonb_ops);

        CREATE INDEX IF NOT EXISTS ix_jco_tags_gin
            ON jsonb_criteria_orders USING gin ((payload->'tags') jsonb_ops);

        CREATE INDEX IF NOT EXISTS ix_jco_customer_tier
            ON jsonb_criteria_orders ((payload->'customer'->>'tier'));

        CREATE INDEX IF NOT EXISTS ix_jco_attempts
            ON jsonb_criteria_orders (((payload->>'attempts')::integer));

        CREATE TABLE IF NOT EXISTS jsonb_dirty_orders (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            payload jsonb NULL
        );
        """;

    private static readonly ConditionalWeakTable<ScenarioDatabase, SchemaGate> SchemaGates = new();

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ScalarComparisonsWideningAndEnumWireMappingRoundTrip(SessionApi api)
    {
        await EnsureSchemaAsync();

        var tenant = Guid.NewGuid();
        var refId = Guid.NewGuid();
        var due = new DateOnly(2026, 12, 25);
        var at = new TimeOnly(14, 30, 15, 123);
        var created = new DateTimeOffset(2026, 12, 21, 10, 20, 30, 500, TimeSpan.Zero);
        var happened = new DateTime(2026, 12, 21, 10, 20, 30, 500, DateTimeKind.Utc);

        var matching = new JsonbCriteriaOrder(
            Guid.NewGuid(),
            tenant,
            "match",
            new JsonbOrderPayload
            {
                Customer = new JsonbCustomer { Tier = "gold", Email = "vip@example.com" },
                Attempts = 5,
                ByteCode = 200,
                UShortCount = 50000,
                UIntSeq = 3_000_000_000u,
                Total = 123.45m,
                Ratio = 1.5f,
                Score = 99.25d,
                Active = true,
                RefId = refId,
                CreatedAt = created,
                HappenedAt = happened,
                DueDate = due,
                At = at,
                Level = JsonbNumericLevel.High,
                TierEnum = JsonbTier.Gold,
            }
        );

        var other = new JsonbCriteriaOrder(
            Guid.NewGuid(),
            tenant,
            "other",
            new JsonbOrderPayload
            {
                Customer = new JsonbCustomer { Tier = "silver", Email = "std@example.com" },
                Attempts = 1,
                ByteCode = 10,
                UShortCount = 5,
                UIntSeq = 7u,
                Total = 5.00m,
                Ratio = 0.25f,
                Score = 1.0d,
                Active = false,
                RefId = Guid.NewGuid(),
                CreatedAt = created.AddHours(-2),
                HappenedAt = happened.AddHours(-2),
                DueDate = due.AddDays(-1),
                At = at.AddHours(-1),
                Level = JsonbNumericLevel.Low,
                TierEnum = JsonbTier.Standard,
            }
        );

        await SeedAsync(api, tenant, matching, other);

        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));

        var found = await ListAsync(
            session
                .Query<JsonbCriteriaOrder>()
                .Where(JsonbCriteriaOrderColumns.Payload.Customer.Tier.Eq("gold"))
                .Where(JsonbCriteriaOrderColumns.Payload.Customer.Email.Like("vip%"))
                .Where(JsonbCriteriaOrderColumns.Payload.Attempts.Gt(3))
                .Where(JsonbCriteriaOrderColumns.Payload.ByteCode.Eq((byte)200))
                .Where(JsonbCriteriaOrderColumns.Payload.UShortCount.Eq((ushort)50000))
                .Where(JsonbCriteriaOrderColumns.Payload.UIntSeq.Eq(3_000_000_000u))
                .Where(JsonbCriteriaOrderColumns.Payload.Total.Ge(123.45m))
                .Where(JsonbCriteriaOrderColumns.Payload.Ratio.Gt(1.0f))
                .Where(JsonbCriteriaOrderColumns.Payload.Score.Lt(100.0d))
                .Where(JsonbCriteriaOrderColumns.Payload.Active.Eq(true))
                .Where(JsonbCriteriaOrderColumns.Payload.RefId.Eq(refId))
                .Where(JsonbCriteriaOrderColumns.Payload.CreatedAt.Eq(created))
                .Where(JsonbCriteriaOrderColumns.Payload.HappenedAt.Eq(happened))
                .Where(JsonbCriteriaOrderColumns.Payload.DueDate.Eq(due))
                .Where(JsonbCriteriaOrderColumns.Payload.At.Eq(at))
                .Where(JsonbCriteriaOrderColumns.Payload.Level.Eq(JsonbNumericLevel.High))
                .Where(JsonbCriteriaOrderColumns.Payload.TierEnum.Eq(JsonbTier.Gold)),
            api
        );

        await Assert.That(Joined(found)).IsEqualTo("match");

        await Assert
            .That(() => JsonbCriteriaOrderColumns.Payload.TierEnum.Eq((JsonbTier)999))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SubMicrosecondRoundingAndDateTimeKindBehaveAsDocumented(SessionApi api)
    {
        await EnsureSchemaAsync();

        var tenant = Guid.NewGuid();
        var sevenDigitTime = new TimeOnly(12, 34, 56).Add(TimeSpan.FromTicks(1_234_567));
        var roundedTime = new TimeOnly(12, 34, 56).Add(TimeSpan.FromTicks(1_234_570));
        var sevenDigitDto = new DateTimeOffset(2026, 5, 1, 8, 0, 0, TimeSpan.Zero).AddTicks(
            1_234_567
        );
        var roundedDto = new DateTimeOffset(2026, 5, 1, 8, 0, 0, TimeSpan.Zero).AddTicks(1_234_570);

        var row = new JsonbCriteriaOrder(
            Guid.NewGuid(),
            tenant,
            "ticks",
            new JsonbOrderPayload
            {
                At = sevenDigitTime,
                CreatedAt = sevenDigitDto,
                HappenedAt = sevenDigitDto.UtcDateTime,
            }
        );

        await SeedAsync(api, tenant, row);

        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));

        // PostgreSQL rounds 7-digit .1234567 to 6-digit microseconds .123457 on cast.
        var matchedTime = await ListAsync(
            session
                .Query<JsonbCriteriaOrder>()
                .Where(JsonbCriteriaOrderColumns.Payload.At.Eq(roundedTime)),
            api
        );
        var matchedDto = await ListAsync(
            session
                .Query<JsonbCriteriaOrder>()
                .Where(JsonbCriteriaOrderColumns.Payload.CreatedAt.Eq(roundedDto)),
            api
        );

        await Assert.That(Joined(matchedTime)).IsEqualTo("ticks");
        await Assert.That(Joined(matchedDto)).IsEqualTo("ticks");

        // In Npgsql 11 on a plain slim data source, DateTimeKind.Unspecified binds as `timestamp`
        // (without throwing) and PostgreSQL implicitly coerces it to `timestamptz` using the
        // session TimeZone GUC — matching under UTC and missing under a non-UTC TimeZone.
        var unspecified = DateTime.SpecifyKind(
            new DateTime(2026, 5, 1, 8, 0, 0).AddTicks(1_234_570),
            DateTimeKind.Unspecified
        );

        await using var utcConn = await database.DataSource.OpenConnectionAsync();
        await using (var utcTx = await utcConn.BeginTransactionAsync())
        {
            await ExecuteOnAsync(utcConn, "SET LOCAL TimeZone = 'UTC';", utcTx);
            await using var utcSession = Factory()
                .WithOptions()
                .Connection(utcConn)
                .Transaction(utcTx)
                .Tenant(TenantIdentifier.From(tenant))
                .OpenSession();

            var underUtc = await ListAsync(
                utcSession
                    .Query<JsonbCriteriaOrder>()
                    .Where(JsonbCriteriaOrderColumns.Payload.HappenedAt.Eq(unspecified)),
                api
            );
            await Assert.That(Joined(underUtc)).IsEqualTo("ticks");
        }

        await using var offsetConn = await database.DataSource.OpenConnectionAsync();
        await using (var offsetTx = await offsetConn.BeginTransactionAsync())
        {
            await ExecuteOnAsync(offsetConn, "SET LOCAL TimeZone = 'America/Sao_Paulo';", offsetTx);
            await using var offsetSession = Factory()
                .WithOptions()
                .Connection(offsetConn)
                .Transaction(offsetTx)
                .Tenant(TenantIdentifier.From(tenant))
                .OpenSession();

            var underOffset = await ListAsync(
                offsetSession
                    .Query<JsonbCriteriaOrder>()
                    .Where(JsonbCriteriaOrderColumns.Payload.HappenedAt.Eq(unspecified)),
                api
            );
            await Assert.That(underOffset).IsEmpty();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task MissingKeyJsonNullSqlNullEmptyHasAllKeysAndDirtyStringScalar(SessionApi api)
    {
        await EnsureSchemaAsync();

        var tenant = Guid.NewGuid();
        var dirtyTenant = Guid.NewGuid();
        var sqlNullId = Guid.NewGuid();
        var jsonNullParentId = Guid.NewGuid();
        var missingLeafId = Guid.NewGuid();
        var jsonNullLeafId = Guid.NewGuid();
        var presentId = Guid.NewGuid();
        var scalarStringId = Guid.NewGuid();

        await InsertRawAsync(sqlNullId, tenant, "sql-null", null);
        await InsertRawAsync(jsonNullParentId, tenant, "json-null-parent", """{"customer":null}""");
        await InsertRawAsync(missingLeafId, tenant, "missing-leaf", """{"customer":{}}""");
        await InsertRawAsync(
            jsonNullLeafId,
            tenant,
            "json-null-leaf",
            """{"customer":{"tier":null}}"""
        );
        await InsertRawAsync(presentId, tenant, "present", """{"customer":{"tier":"gold"}}""");
        await InsertRawAsync(scalarStringId, dirtyTenant, "dirty-scalar", "\"gold\"");

        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));

        var nulls = await ListAsync(
            session
                .Query<JsonbCriteriaOrder>()
                .Where(JsonbCriteriaOrderColumns.Payload.Customer.Tier.IsNull()),
            api
        );

        await Assert
            .That(Joined(nulls))
            .IsEqualTo("json-null-leaf,json-null-parent,missing-leaf,sql-null");

        var hasTierKey = await ListAsync(
            session
                .Query<JsonbCriteriaOrder>()
                .Where(JsonbCriteriaOrderColumns.Payload.Customer.HasKey("tier")),
            api
        );

        // HasKey returns true even when the stored value is JSON null.
        await Assert.That(Joined(hasTierKey)).IsEqualTo("json-null-leaf,present");

        // Empty HasAllKeys([]) matches non-null JSON values and yields NULL (falsy) on SQL NULL rows.
        var allEmpty = await ListAsync(
            session
                .Query<JsonbCriteriaOrder>()
                .Where(JsonbCriteriaOrderColumns.Payload.HasAllKeys()),
            api
        );

        await Assert
            .That(Joined(allEmpty))
            .IsEqualTo("json-null-leaf,json-null-parent,missing-leaf,present");

        // Dirty-row PostgreSQL `?` also matches a JSON string scalar equal to the key. Use Count
        // so hydration does not try to deserialize the dirty scalar string into JsonbOrderPayload.
        await using var dirtySession = Factory().OpenSession(TenantIdentifier.From(dirtyTenant));
        var scalarMatchCount = await CountAsync(
            dirtySession
                .Query<JsonbCriteriaOrder>()
                .Where(JsonbCriteriaOrderColumns.Payload.HasKey("gold")),
            api
        );

        await Assert.That(scalarMatchCount).IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InvalidCastAndInvalidContainsJsonPropagate22P02(SessionApi api)
    {
        await EnsureSchemaAsync();

        var tenant = Guid.NewGuid();
        // Use a table without the `::integer` expression index so PostgreSQL lets the dirty row be
        // inserted and raises 22P02 at query time instead of INSERT time.
        await InsertDirtyAsync(Guid.NewGuid(), tenant, """{"attempts":"abc"}""");

        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));

        var badCast = await Assert
            .That(async () =>
                await ListAsync(
                    session
                        .Query<JsonbDirtyOrder>()
                        .Where(JsonbDirtyOrderColumns.Payload.Attempts.Gt(3)),
                    api
                )
            )
            .Throws<PostgresException>();

        await Assert.That(badCast!.SqlState).IsEqualTo("22P02");

        var badJson = await Assert
            .That(async () =>
                await ListAsync(
                    session
                        .Query<JsonbCriteriaOrder>()
                        .Where(JsonbCriteriaOrderColumns.Payload.ContainsJson("{not valid")),
                    api
                )
            )
            .Throws<PostgresException>();

        await Assert.That(badJson!.SqlState).IsEqualTo("22P02");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ContainmentKeysArraysDictionariesOrderingPagingTenantAndStateless(
        SessionApi api
    )
    {
        await EnsureSchemaAsync();

        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        var o1 = new JsonbCriteriaOrder(
            Guid.NewGuid(),
            tenantA,
            "o1",
            new JsonbOrderPayload
            {
                Customer = new JsonbCustomer { Tier = "gold" },
                Attempts = 2,
                Tags = ["vip", "eu"],
                Labels = new Dictionary<string, string>
                {
                    [""] = "empty-key",
                    ["   "] = "space-key",
                    ["a'b"] = "quoted-key",
                },
            },
            meta: new Dictionary<string, string> { ["k1"] = "v1", [""] = "blank" }
        );

        var o2 = new JsonbCriteriaOrder(
            Guid.NewGuid(),
            tenantA,
            "o2",
            new JsonbOrderPayload
            {
                Customer = new JsonbCustomer { Tier = "platinum" },
                Attempts = 9,
                Tags = ["vip"],
                Labels = new Dictionary<string, string> { ["region"] = "us" },
            }
        );

        var o3 = new JsonbCriteriaOrder(
            Guid.NewGuid(),
            tenantA,
            "o3",
            new JsonbOrderPayload
            {
                Customer = new JsonbCustomer { Tier = "bronze" },
                Attempts = 5,
                Tags = ["bulk"],
            }
        );

        var otherTenant = new JsonbCriteriaOrder(
            Guid.NewGuid(),
            tenantB,
            "other-tenant",
            new JsonbOrderPayload
            {
                Customer = new JsonbCustomer { Tier = "gold" },
                Attempts = 99,
                Tags = ["vip", "eu"],
            }
        );

        await SeedAsync(api, tenantA, o1, o2, o3);
        await SeedAsync(api, tenantB, otherTenant);

        await using (var session = Factory().OpenSession(TenantIdentifier.From(tenantA)))
        {
            var containsProbe = await ListAsync(
                session
                    .Query<JsonbCriteriaOrder>()
                    .Where(JsonbCriteriaOrderColumns.Payload.Contains(o1.Payload!)),
                api
            );
            await Assert.That(Joined(containsProbe)).IsEqualTo("o1");

            var contains = await ListAsync(
                session
                    .Query<JsonbCriteriaOrder>()
                    .Where(
                        JsonbCriteriaOrderColumns.Payload.ContainsJson(
                            """{"customer":{"tier":"gold"}}"""
                        )
                    ),
                api
            );
            await Assert.That(Joined(contains)).IsEqualTo("o1");

            var nestedContains = await ListAsync(
                session
                    .Query<JsonbCriteriaOrder>()
                    .Where(
                        JsonbCriteriaOrderColumns.Payload.Customer.ContainsJson(
                            """{"tier":"platinum"}"""
                        )
                    ),
                api
            );
            await Assert.That(Joined(nestedContains)).IsEqualTo("o2");

            var arrayAll = await ListAsync(
                session
                    .Query<JsonbCriteriaOrder>()
                    .Where(JsonbCriteriaOrderColumns.Payload.Tags.HasAllElements("vip", "eu")),
                api
            );
            await Assert.That(Joined(arrayAll)).IsEqualTo("o1");

            var arrayAny = await ListAsync(
                session
                    .Query<JsonbCriteriaOrder>()
                    .Where(JsonbCriteriaOrderColumns.Payload.Tags.HasAnyElement("eu", "bulk")),
                api
            );
            await Assert.That(Joined(arrayAny)).IsEqualTo("o1,o3");

            var dictKeys = await ListAsync(
                session
                    .Query<JsonbCriteriaOrder>()
                    .Where(JsonbCriteriaOrderColumns.Payload.Labels.HasKey(""))
                    .Where(JsonbCriteriaOrderColumns.Payload.Labels.Entry("").Eq("empty-key"))
                    .Where(JsonbCriteriaOrderColumns.Payload.Labels.Entry("   ").Eq("space-key"))
                    .Where(JsonbCriteriaOrderColumns.Payload.Labels.Entry("a'b").Eq("quoted-key")),
                api
            );
            await Assert.That(Joined(dictKeys)).IsEqualTo("o1");

            var rootDict = await ListAsync(
                session
                    .Query<JsonbCriteriaOrder>()
                    .Where(JsonbCriteriaOrderColumns.Meta.HasKey(""))
                    .Where(JsonbCriteriaOrderColumns.Meta.Entry("k1").Eq("v1")),
                api
            );
            await Assert.That(Joined(rootDict)).IsEqualTo("o1");

            // Ordering + paging + tenant isolation (tenantB's "other-tenant" never appears)
            var paged = await ListAsync(
                session
                    .Query<JsonbCriteriaOrder>()
                    .OrderBy(JsonbCriteriaOrderColumns.Payload.Attempts.Desc())
                    .Skip(1)
                    .Take(2),
                api
            );
            await Assert.That(Ordered(paged)).IsEqualTo("o3,o1");
        }

        // Stateless session works identically
        await using var stateless = Factory().OpenStatelessSession(TenantIdentifier.From(tenantA));
        var statelessRows = await ListAsync(
            stateless
                .Query<JsonbCriteriaOrder>()
                .Where(JsonbCriteriaOrderColumns.Payload.Tags.HasElement("vip"))
                .OrderBy(JsonbCriteriaOrderColumns.Payload.Attempts.Asc()),
            api
        );

        await Assert.That(Ordered(statelessRows)).IsEqualTo("o1,o2");
    }

    [Test]
    public async Task ExplainUsesExpectedIndexesAndTemporalCastIndexesFailWith42P17()
    {
        await EnsureSchemaAsync();

        var tenant = Guid.NewGuid();
        var capture = new StatementCaptureLoggerFactory();

        var capturingFactory = SessionFactory.Create(
            NpgsqlProvider.Create(database.DataSource),
            TorporMappings.AddTo,
            TenantIsolation.None,
            new SessionDiagnostics { LoggerFactory = capture }
        );

        var plans = new (
            Criterion<JsonbCriteriaOrder> Predicate,
            Action<NpgsqlCommand> BindPredicate,
            string ExpectedIndex
        )[]
        {
            (
                JsonbCriteriaOrderColumns.Payload.ContainsJson("""{"customer":{"tier":"gold"}}"""),
                cmd =>
                    cmd.Parameters.Add(
                        new NpgsqlParameter<string>
                        {
                            TypedValue = """{"customer":{"tier":"gold"}}""",
                            DataTypeName = "jsonb",
                        }
                    ),
                "ix_jco_payload_gin"
            ),
            (
                JsonbCriteriaOrderColumns.Payload.HasKey("customer"),
                cmd => cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "customer" }),
                "ix_jco_payload_gin"
            ),
            (
                JsonbCriteriaOrderColumns.Payload.Tags.HasElement("vip"),
                cmd => cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "vip" }),
                "ix_jco_tags_gin"
            ),
            (
                JsonbCriteriaOrderColumns.Payload.Customer.Tier.Eq("gold"),
                cmd => cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = "gold" }),
                "ix_jco_customer_tier"
            ),
            (
                JsonbCriteriaOrderColumns.Payload.Attempts.Gt(3),
                cmd => cmd.Parameters.Add(new NpgsqlParameter<int> { TypedValue = 3 }),
                "ix_jco_attempts"
            ),
        };

        var capturedStatements = new List<(
            string Sql,
            Action<NpgsqlCommand> BindPredicate,
            string ExpectedIndex
        )>(plans.Length);

        await using (var session = capturingFactory.OpenSession(TenantIdentifier.From(tenant)))
        {
            foreach (var (predicate, bindPredicate, expectedIndex) in plans)
            {
                capture.Reset();

                _ = await session.Query<JsonbCriteriaOrder>().Where(predicate).ListAsync();

                var sql = capture.LastStatement;

                await Assert.That(sql).IsNotNull();
                capturedStatements.Add((sql!, bindPredicate, expectedIndex));
            }
        }

        await using var connection = await database.DataSource.OpenConnectionAsync();

        await using (var transaction = await connection.BeginTransactionAsync())
        {
            await ExecuteOnAsync(connection, "SET LOCAL enable_seqscan = off;", transaction);

            foreach (var (sql, bindPredicate, expectedIndex) in capturedStatements)
            {
                await using var cmd = new NpgsqlCommand($"EXPLAIN {sql}", connection, transaction);
                bindPredicate(cmd);
                cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });

                var lines = new List<string>();

                await using var reader = await cmd.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    lines.Add(reader.GetString(0));
                }

                await Assert.That(string.Join("\n", lines)).Contains(expectedIndex).Because(sql);
            }
        }

        // Temporal casts from text are STABLE (depend on TimeZone/DateStyle), so B-tree fails with 42P17.
        var unstableExpressions = new[]
        {
            "((payload->>'createdAt')::timestamptz)",
            "((payload->>'happenedAt')::timestamp)",
            "((payload->>'dueDate')::date)",
            "((payload->>'duration')::interval)",
        };

        foreach (var expr in unstableExpressions)
        {
            var ex = await Assert
                .That(async () =>
                    await ExecuteOnAsync(
                        connection,
                        $"CREATE INDEX ix_jco_tmp_bad ON jsonb_criteria_orders ({expr});"
                    )
                )
                .Throws<PostgresException>();

            await Assert.That(ex!.SqlState).IsEqualTo("42P17").Because(expr);
        }
    }

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), TorporMappings.AddTo);

    private async Task SeedAsync(SessionApi api, Guid tenant, params JsonbCriteriaOrder[] orders)
    {
        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));

        foreach (var order in orders)
        {
            session.Add(order);
        }

        await session.Flush(api);
    }

    private async Task InsertRawAsync(Guid id, Guid tenant, string code, string? payloadJson)
    {
        await using var command = database.DataSource.CreateCommand(
            "INSERT INTO jsonb_criteria_orders (id, tenant_id, code, payload) VALUES ($1, $2, $3, $4)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = code });
        command.Parameters.Add(
            payloadJson is null
                ? new NpgsqlParameter { Value = DBNull.Value, DataTypeName = "jsonb" }
                : new NpgsqlParameter<string> { TypedValue = payloadJson, DataTypeName = "jsonb" }
        );

        await command.ExecuteNonQueryAsync();
    }

    private async Task InsertDirtyAsync(Guid id, Guid tenant, string payloadJson)
    {
        await using var command = database.DataSource.CreateCommand(
            "INSERT INTO jsonb_dirty_orders (id, tenant_id, payload) VALUES ($1, $2, $3)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });

        command.Parameters.Add(
            new NpgsqlParameter<string> { TypedValue = payloadJson, DataTypeName = "jsonb" }
        );

        await command.ExecuteNonQueryAsync();
    }

    private async Task EnsureSchemaAsync()
    {
        var gate = SchemaGates.GetOrCreateValue(database);

        if (gate.Ready)
        {
            return;
        }

        await gate.Lock.WaitAsync();

        try
        {
            if (gate.Ready)
            {
                return;
            }

            await using var cmd = database.DataSource.CreateCommand(SchemaDdl);
            await cmd.ExecuteNonQueryAsync();
            gate.Ready = true;
        }
        finally
        {
            gate.Lock.Release();
        }
    }

    private static string Joined(IEnumerable<JsonbCriteriaOrder> rows) =>
        string.Join(",", rows.Select(o => o.Code).Order(StringComparer.Ordinal));

    private static string Ordered(IEnumerable<JsonbCriteriaOrder> rows) =>
        string.Join(",", rows.Select(o => o.Code));

    private static async ValueTask<IList<TEntity>> ListAsync<TEntity>(
        ICriteria<TEntity> query,
        SessionApi api
    )
        where TEntity : class => api == SessionApi.Sync ? query.List() : await query.ListAsync();

    private static async ValueTask<long> CountAsync<TEntity>(
        ICriteria<TEntity> query,
        SessionApi api
    )
        where TEntity : class => api == SessionApi.Sync ? query.Count() : await query.CountAsync();

    private static async Task ExecuteOnAsync(
        NpgsqlConnection connection,
        string sql,
        NpgsqlTransaction? transaction = null
    )
    {
        await using var cmd = new NpgsqlCommand(sql, connection, transaction);
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class SchemaGate
    {
        public volatile bool Ready;

        public SemaphoreSlim Lock { get; } = new(1, 1);
    }

    private sealed class StatementCaptureLoggerFactory : ILoggerFactory
    {
        private string? _lastStatement;

        public string? LastStatement => _lastStatement;

        public void Reset() => _lastStatement = null;

        public ILogger CreateLogger(string categoryName) =>
            categoryName == TorporDiagnostics.StatementLogCategory
                ? new CaptureLogger(this)
                : NullLogger.Instance;

        public void AddProvider(ILoggerProvider provider) { }

        public void Dispose() { }

        private sealed class CaptureLogger(StatementCaptureLoggerFactory owner) : ILogger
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
                if (
                    eventId.Id != TorporDiagnostics.StatementExecutedEventId
                    || state is not IReadOnlyList<KeyValuePair<string, object?>> values
                )
                {
                    return;
                }

                for (var i = 0; i < values.Count; i++)
                {
                    if (values[i].Key == "Statement" && values[i].Value is string statement)
                    {
                        owner._lastStatement = statement;
                        return;
                    }
                }
            }
        }

        private sealed class NullLogger : ILogger
        {
            public static NullLogger Instance { get; } = new();

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => false;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter
            ) { }
        }
    }
}
