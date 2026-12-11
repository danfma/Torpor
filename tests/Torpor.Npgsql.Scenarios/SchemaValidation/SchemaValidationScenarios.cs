using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.MultiTenancy;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;

namespace Torpor.Npgsql.Scenarios.SchemaValidation;

/// <summary>
/// <see cref="SessionFactory.ValidateSchemaAsync(System.Threading.CancellationToken)"/> (ADR-0029)
/// against a real PostgreSQL catalog: a schema built to match passes, enum DDL included as Torpor
/// writes it and PostgreSQL normalizes it; a deliberately broken one reports every mismatch in one
/// exception; a schema route is validated per tenant. Each scenario works in schemas of its own,
/// reached through the search path of a schema route's pool, so the unqualified tables resolve
/// there. A suite inherits them with <c>[InheritsTests]</c>, so they run under JIT and Native AOT.
/// </summary>
public abstract class SchemaValidationScenarios(ScenarioDatabase database)
{
    /// <summary>
    /// The schema-qualified table, shared by every scenario and created once with the scenario
    /// database: it matches whatever the search path.
    /// </summary>
    internal const string RegistryDdl = """
        CREATE SCHEMA IF NOT EXISTS sv_registry;
        CREATE TABLE IF NOT EXISTS sv_registry.catalogues (id uuid PRIMARY KEY, title text NOT NULL);
        """;

    /// <summary>
    /// Tables that match the mappings, with the tolerated equivalences (a <c>varchar</c>, a
    /// domain over a domain over <c>text</c> and an array of a domain for strings,
    /// <c>numeric(12,2)</c> for a decimal), a column made NOT NULL by its domain, and unmapped
    /// columns that need no value, one of them through its domain's default.
    /// </summary>
    private const string MatchingDdl = """
        CREATE DOMAIN sv_label AS text;
        CREATE DOMAIN sv_short_label AS sv_label;
        CREATE DOMAIN sv_required AS text NOT NULL;
        CREATE DOMAIN sv_defaulted AS text NOT NULL DEFAULT 'imported';
        CREATE TYPE sv_mood AS ENUM ('Calm', 'Loud');
        CREATE TABLE makers (id uuid PRIMARY KEY, name varchar(80) NOT NULL);
        CREATE TABLE parts (
            id uuid PRIMARY KEY, label sv_short_label NOT NULL, maker_id uuid NOT NULL REFERENCES makers (id)
        );
        CREATE TABLE instruments (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            name sv_required,
            note text NULL,
            price numeric(12, 2) NOT NULL,
            quantity integer NOT NULL,
            serial bigint NULL,
            active boolean NOT NULL,
            listed_at timestamptz NOT NULL,
            released_on date NULL,
            photo bytea NULL,
            version integer NOT NULL,
            status text NOT NULL,
            level integer NOT NULL,
            traits integer NOT NULL,
            mood sv_mood NOT NULL,
            spec jsonb NULL,
            maker_id uuid NULL REFERENCES makers (id),
            tags sv_label[] NOT NULL,
            created_at timestamptz NOT NULL DEFAULT now(),
            origin sv_defaulted NOT NULL,
            legacy text NULL
        );
        """;

    /// <summary>
    /// The same tables, broken thirteen ways, two of them through a NOT NULL domain; the enum DDL is
    /// written by hand to break it too.
    /// </summary>
    private const string BrokenDdl = """
        CREATE TYPE sv_mood AS ENUM ('Calm');
        CREATE DOMAIN sv_required AS text NOT NULL;
        CREATE DOMAIN sv_count AS bigint NOT NULL;
        CREATE TABLE makers (id uuid PRIMARY KEY, name text NOT NULL);
        CREATE TABLE instruments (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            name text NULL,
            note text NOT NULL,
            price text NOT NULL,
            serial sv_count,
            active boolean NOT NULL,
            listed_at timestamptz NOT NULL,
            released_on date NULL,
            photo bytea NULL,
            version bigint NOT NULL,
            status text NOT NULL,
            level integer NOT NULL CONSTRAINT instruments_level_enum_check CHECK (level IN (-1, 1, 2, 3)),
            traits integer NOT NULL CONSTRAINT instruments_traits_enum_check CHECK ((traits & ~3) = 0),
            mood sv_mood NOT NULL,
            spec json NULL,
            maker_id uuid NULL,
            tags text[] NOT NULL,
            extra_code sv_required,
            legacy text NOT NULL
        );
        """;

    private static readonly string[] BrokenMismatches =
    [
        "MissingColumn|instruments|quantity",
        "ColumnType|instruments|price",
        "ColumnAllowsNull|instruments|name",
        "ColumnRejectsNull|instruments|note",
        "UnmappedRequiredColumn|instruments|legacy",
        "UnmappedRequiredColumn|instruments|extra_code",
        "ColumnRejectsNull|instruments|serial",
        "ColumnType|instruments|spec",
        "ColumnType|instruments|version",
        "EnumTypeLabels|instruments|mood",
        "MissingEnumConstraint|instruments|status",
        "EnumConstraintValues|instruments|level",
        "MissingTable|parts|",
    ];

    [Test]
    public async Task AMatchingSchemaPasses()
    {
        await using var schema = await MatchingAsync();

        await Factory(schema.Provider).ValidateSchemaAsync();
    }

    [Test]
    public async Task TheEnumDdlTorporWritesIsReadBackAsTheMappingsValues()
    {
        await using var schema = await MatchingAsync();

        var checks = await ScalarAsync(
            $"SELECT count(*) FROM pg_constraint c JOIN pg_namespace n ON n.oid = c.connamespace WHERE n.nspname = '{schema.Name}' AND c.contype = 'c'"
        );

        // Three constraints (text, integer with a negative value, flags) and one native type.
        await Assert.That(checks).IsEqualTo(3L);
        await Factory(schema.Provider).ValidateSchemaAsync();
    }

    [Test]
    public async Task ABrokenSchemaReportsEveryMismatchInOneException()
    {
        await using var schema = await SchemaAsync(BrokenDdl, enumDdl: false);

        var exception = await Assert
            .That(() => Factory(schema.Provider).ValidateSchemaAsync())
            .Throws<SchemaValidationException>();

        await Assert.That(Described(exception!.Mismatches)).IsEqualTo(Described(BrokenMismatches));
        await Assert.That(exception.Message).Contains("(13 mismatches)");
        await Assert.That(exception.Message).Contains($"'{schema.Name}.instruments'");
    }

    [Test]
    public async Task EachSchemaRouteIsValidatedForItsTenant()
    {
        await using var matching = await MatchingAsync();
        await using var broken = await SchemaAsync(BrokenDdl, enumDdl: false);

        var good = TenantIdentifier.From(Guid.NewGuid());
        var bad = TenantIdentifier.From(Guid.NewGuid());
        var routes = new Dictionary<TenantIdentifier, DatabaseProvider>
        {
            [good] = matching.Provider,
            [bad] = broken.Provider,
        };

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(database.DataSource),
            SchemaValidationMappings.AddTo,
            TenantIsolation.Database(new Routes(routes))
        );

        await factory.ValidateSchemaAsync(good);

        var exception = await Assert
            .That(() => factory.ValidateSchemaAsync(bad))
            .Throws<SchemaValidationException>();

        await Assert.That(Described(exception!.Mismatches)).IsEqualTo(Described(BrokenMismatches));
        await Assert.That(() => factory.ValidateSchemaAsync()).Throws<InvalidOperationException>();
    }

    /// <summary>
    /// What the reader asks the real catalog: an identity and a stored generated column need no
    /// value, a view's nullability is not compared, a partitioned table resolves, a mixed-case
    /// table and column match exactly, a component's columns are compared one by one, and a mapped
    /// schema that does not exist is a missing table, not an error.
    /// </summary>
    [Test]
    public async Task TheCatalogsOwnRulesApply()
    {
        await using var schema = await SchemaAsync(CatalogRulesDdl, enumDdl: false);

        var exception = await Assert
            .That(() =>
                SessionFactory
                    .Create(schema.Provider, CatalogRuleMappings.AddTo)
                    .ValidateSchemaAsync()
            )
            .Throws<SchemaValidationException>();

        await Assert
            .That(Described(exception!.Mismatches))
            .IsEqualTo("MissingTable|sv_no_such_schema.ghosts|");
    }

    private const string CatalogRulesDdl = """
        CREATE TABLE "Gauges" (
            id uuid PRIMARY KEY,
            "ReadingValue" integer NOT NULL,
            range_low integer NOT NULL,
            range_high integer NULL,
            seq bigint GENERATED ALWAYS AS IDENTITY,
            doubled integer NOT NULL GENERATED ALWAYS AS ("ReadingValue" * 2) STORED
        );
        CREATE TABLE gauge_sources (id uuid PRIMARY KEY, label text NOT NULL);
        CREATE VIEW gauge_summaries AS SELECT id, label FROM gauge_sources;
        CREATE TABLE shards (id uuid NOT NULL, region text NOT NULL) PARTITION BY LIST (region);
        CREATE TABLE shards_eu PARTITION OF shards FOR VALUES IN ('eu');
        """;

    private static string Described(IEnumerable<SchemaMismatch> mismatches) =>
        Described(mismatches.Select(m => $"{m.Kind}|{m.Table}|{m.Column}"));

    /// <summary>The descriptions sorted and joined, compared as text: AOT-safe, unlike collection equivalence.</summary>
    private static string Described(IEnumerable<string> descriptions) =>
        string.Join("\n", descriptions.Order(StringComparer.Ordinal));

    private static SessionFactory Factory(DatabaseProvider provider) =>
        SessionFactory.Create(provider, SchemaValidationMappings.AddTo);

    private Task<ValidatedSchema> MatchingAsync() => SchemaAsync(MatchingDdl, enumDdl: true);

    /// <summary>
    /// Creates a schema of its own with <paramref name="ddl"/> and a schema route's pool whose
    /// search path is that schema. With <paramref name="enumDdl"/>, the enum check constraints
    /// are the ones <see cref="SessionFactory.EnumDdl"/> writes (the native type is in the DDL).
    /// </summary>
    private async Task<ValidatedSchema> SchemaAsync(string ddl, bool enumDdl)
    {
        var name = $"sv_{Guid.NewGuid():N}";
        var schema = PostgreSqlSchemaName.From(name);
        var constraints = enumDdl
            ? string.Join(
                ";\n",
                Factory(NpgsqlProvider.Create(database.DataSource))
                    .EnumDdl()
                    .Where(statement => statement is Sql.Enums.AddEnumConstraintDdl)
                    .Select(statement => statement.Sql)
            )
            : "";

        await using (
            var create = database.DataSource.CreateCommand(
                $"""
                CREATE SCHEMA {schema.Quoted};
                SET search_path TO {schema.Quoted};
                {ddl}
                {constraints};
                RESET search_path;
                """
            )
        )
        {
            await create.ExecuteNonQueryAsync();
        }

        var pool = NpgsqlTenantSchema.CreateDataSource(database.ConnectionString, schema);

        return new ValidatedSchema(name, pool, database.DataSource);
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        return await command.ExecuteScalarAsync();
    }

    /// <summary>A schema of one scenario and its route's pool; disposing drops both.</summary>
    private sealed class ValidatedSchema(
        string name,
        NpgsqlDataSource pool,
        NpgsqlDataSource server
    ) : IAsyncDisposable
    {
        public string Name { get; } = name;

        public DatabaseProvider Provider { get; } = NpgsqlProvider.Create(pool);

        public async ValueTask DisposeAsync()
        {
            await pool.DisposeAsync();

            await using var drop = server.CreateCommand($"DROP SCHEMA \"{Name}\" CASCADE");

            await drop.ExecuteNonQueryAsync();
        }
    }

    private sealed class Routes(Dictionary<TenantIdentifier, DatabaseProvider> routes)
        : IMultiTenancyConnectionProvider
    {
        public DatabaseProvider ResolveProvider(TenantIdentifier tenant) => routes[tenant];
    }
}
