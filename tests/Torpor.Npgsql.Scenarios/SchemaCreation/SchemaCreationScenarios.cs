using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Persistence;
using Torpor.Npgsql.MultiTenancy;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Inheritance.Mapped;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.SchemaCreation;

/// <summary>
/// <see cref="SessionFactory.GenerateSchemaCreationScript"/> (ADR-0040) against a real PostgreSQL:
/// the script runs on an empty database, validation then finds nothing, and the keys and indexes,
/// which validation does not compare, are read from the catalog and compared with lists written by
/// hand. A suite inherits them with <c>[InheritsTests]</c>, so they run under JIT and Native AOT.
/// </summary>
public abstract class SchemaCreationScenarios(ScenarioDatabase database)
{
    private const string ConstraintsQuery = """
        SELECT conrelid::regclass::text, conname::text, pg_get_constraintdef(oid)
        FROM pg_constraint
        WHERE contype IN ('p', 'f')
          AND connamespace::regnamespace::text NOT IN ('pg_catalog', 'information_schema')
        ORDER BY conrelid::regclass::text COLLATE "C", conname COLLATE "C"
        """;

    private const string IndexesQuery = """
        SELECT pg_get_indexdef(i.indexrelid)
        FROM pg_index i
        JOIN pg_class c ON c.oid = i.indexrelid
        WHERE c.relnamespace::regnamespace::text NOT IN ('pg_catalog', 'pg_toast', 'information_schema')
        ORDER BY c.relname COLLATE "C"
        """;

    // The snapshot test of the sample pins the text, under Native AOT too
    // (scripts/test-aot-spikes.sh); here the data source reaches no server.
    [Test]
    public async Task BuildingTheSampleScriptOpensNoConnection()
    {
        await using var unreachable = NpgsqlDataSource.Create(
            "Host=127.0.0.1;Port=1;Username=nobody;Database=nothing"
        );

        var script = SessionFactory
            .Create(NpgsqlProvider.Create(unreachable), OrderingMappings.AddTo)
            .GenerateSchemaCreationScript();

        await Assert.That(script.ToString()).Contains("CREATE TABLE \"orders\"");
    }

    [Test]
    public async Task TheSampleSchemaValidatesAndHasTheseKeys()
    {
        await using var created = await CreatedAsync(OrderingMappings.AddTo);

        await created.Factory.ValidateSchemaAsync();

        await Assert
            .That(await created.Database.RowsAsync(ConstraintsQuery))
            .IsEqualTo(
                Lines(
                    "customers|customers_pkey|PRIMARY KEY (id)",
                    "order_lines|order_lines_order_id_fkey|FOREIGN KEY (order_id) REFERENCES orders(id)",
                    "order_lines|order_lines_pkey|PRIMARY KEY (id)",
                    "orders|orders_customer_id_fkey|FOREIGN KEY (customer_id) REFERENCES customers(id)",
                    "orders|orders_pkey|PRIMARY KEY (id)"
                )
            );

        await Assert
            .That(await created.Database.RowsAsync(IndexesQuery))
            .IsEqualTo(
                Lines(
                    "CREATE UNIQUE INDEX customers_pkey ON public.customers USING btree (id)",
                    "CREATE INDEX order_lines_order_id_idx ON public.order_lines USING btree (order_id)",
                    "CREATE UNIQUE INDEX order_lines_pkey ON public.order_lines USING btree (id)",
                    "CREATE UNIQUE INDEX orders_pkey ON public.orders USING btree (id)"
                )
            );
    }

    [Test]
    public async Task ATenantModelValidatesAndHasTheseKeys()
    {
        await using var created = await CreatedAsync(ScriptedMappings.Tenants);

        await created.Factory.ValidateSchemaAsync();

        await Assert
            .That(await created.Database.RowsAsync(ConstraintsQuery))
            .IsEqualTo(
                Lines(
                    "logistics.regional_distribution_warehouses|regional_distribution_warehouses_pkey|PRIMARY KEY (tenant_id, id)",
                    "regional_distribution_storage_bins|regional_distribution_storage_bins_pkey|PRIMARY KEY (tenant_id, id)",
                    "regional_distribution_storage_bins|regional_distribution_storage_bins_tenant_id_regi_2146247b_fkey|FOREIGN KEY (tenant_id, regional_warehouse_id) REFERENCES logistics.regional_distribution_warehouses(tenant_id, id)",
                    "warehouse_labels|warehouse_labels_tenant_id_warehouse_id_fkey|FOREIGN KEY (tenant_id, warehouse_id) REFERENCES logistics.regional_distribution_warehouses(tenant_id, id)"
                )
            );

        await Assert
            .That(await created.Database.RowsAsync(IndexesQuery))
            .IsEqualTo(
                Lines(
                    "CREATE UNIQUE INDEX regional_distribution_storage_bins_pkey ON public.regional_distribution_storage_bins USING btree (tenant_id, id)",
                    "CREATE INDEX regional_distribution_storage_bins_tenant_id_regio_2146247b_idx ON public.regional_distribution_storage_bins USING btree (tenant_id, regional_warehouse_id)",
                    "CREATE UNIQUE INDEX regional_distribution_warehouses_pkey ON logistics.regional_distribution_warehouses USING btree (tenant_id, id)",
                    "CREATE INDEX warehouse_labels_tenant_id_warehouse_id_idx ON public.warehouse_labels USING btree (tenant_id, warehouse_id)"
                )
            );
    }

    [Test]
    public async Task ATableOfEveryTypeValidates()
    {
        await using var created = await CreatedAsync(ScriptedMappings.Types);

        await created.Factory.ValidateSchemaAsync();

        await Assert
            .That(
                await created.Database.RowsAsync(
                    """
                    SELECT attname::text, format_type(atttypid, atttypmod)
                    FROM pg_attribute
                    WHERE attrelid = 'specimens'::regclass AND attnum > 0
                    ORDER BY attnum
                    """
                )
            )
            .IsEqualTo(
                Lines(
                    "id|uuid",
                    "flag|boolean",
                    "byte|smallint",
                    "signed|smallint",
                    "short|smallint",
                    "int|integer",
                    "long|bigint",
                    "float|real",
                    "double|double precision",
                    "decimal|numeric",
                    "text|text",
                    "letter|text",
                    "key|uuid",
                    "moment|timestamp with time zone",
                    "instant|timestamp with time zone",
                    "day|date",
                    "time|time without time zone",
                    "span|interval",
                    "bytes|bytea",
                    "numbers|integer[]",
                    "words|text[]",
                    "missing|integer"
                )
            );
    }

    [Test]
    public async Task ASharedTableKeepsNotNullAndIsReferencedByItsOtherEntity()
    {
        await using var created = await CreatedAsync(ScriptedMappings.SharedTable);

        await created.Factory.ValidateSchemaAsync();

        await Assert
            .That(
                await created.Database.RowsAsync(
                    "SELECT attname::text, attnotnull::text FROM pg_attribute WHERE attrelid = 'folders'::regclass AND attnum > 0 ORDER BY attnum"
                )
            )
            .IsEqualTo(Lines("id|true", "name|true"));

        await Assert
            .That(await created.Database.RowsAsync(ConstraintsQuery))
            .Contains(
                "shortcuts|shortcuts_folder_id_fkey|FOREIGN KEY (folder_id) REFERENCES folders(id)"
            );
    }

    [Test]
    public async Task ADefaultLetsTheEntityThatLeavesARequiredColumnOutInsert()
    {
        await using var created = await CreatedAsync(ScriptedMappings.SharedTable);

        var refused = await Assert
            .That(async () => await InsertAsync(created.Factory, new Folder()))
            .Throws<PostgresException>();

        await Assert.That(refused!.SqlState).IsEqualTo(PostgresErrorCodes.NotNullViolation);

        await created.Database.ExecuteAsync(
            """ALTER TABLE "folders" ALTER COLUMN "name" SET DEFAULT '';"""
        );

        await InsertAsync(created.Factory, new Folder());
        await created.Factory.ValidateSchemaAsync();
    }

    [Test]
    public async Task ANativeEnumNamedLikeACatalogTypeWorksWithItsSchema()
    {
        await using var created = await CreatedAsync(ScriptedMappings.CatalogNamedEnum);

        await created.Database.ExecuteAsync(
            """INSERT INTO "dials" VALUES (gen_random_uuid(), 'Square');"""
        );

        await created.Factory.ValidateSchemaAsync();

        await Assert
            .That(
                await created.Database.RowsAsync(
                    """SELECT n.nspname::text, t.typtype::text FROM pg_attribute a JOIN pg_type t ON t.oid = a.atttypid JOIN pg_namespace n ON n.oid = t.typnamespace WHERE a.attrelid = 'dials'::regclass AND a.attname = 'shape'"""
                )
            )
            .IsEqualTo("public|e");
    }

    [Test]
    public async Task TheDialectKnowsEveryNameOfTheCatalog()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        var types = await empty.RowsAsync(
            "SELECT typname::text FROM pg_type WHERE typnamespace = 'pg_catalog'::regnamespace"
        );

        var relations = await empty.RowsAsync(
            "SELECT relname::text FROM pg_class WHERE relnamespace = 'pg_catalog'::regnamespace AND relkind IN ('r', 'v', 'm')"
        );

        var dialect = PostgreSqlDialect.Instance;
        var unknownTypes = types.Split('\n').Where(name => !dialect.IsCatalogTypeName(name));

        var unknownRelations = relations
            .Split('\n')
            .Where(name => !dialect.IsCatalogRelationName(name));

        await Assert.That(Lines(unknownTypes)).IsEqualTo("");
        await Assert.That(Lines(unknownRelations)).IsEqualTo("");
    }

    [Test]
    public async Task EveryMappingOfTheScenariosValidates()
    {
        await using var created = await CreatedAsync(TorporMappings.AddTo);

        await created.Factory.ValidateSchemaAsync();
    }

    [Test]
    public async Task AHierarchyHasTheKeysOfEveryTypeAndRequiresNoSubtypeColumn()
    {
        await using var created = await CreatedAsync(TorporMappings.AddTo);

        await Assert
            .That(
                await created.Database.RowsAsync(
                    """
                    SELECT attname::text, attnotnull::text
                    FROM pg_attribute
                    WHERE attrelid = 'tph_gen_assoc.campaigns'::regclass AND attnum > 0
                    ORDER BY attname::text COLLATE "C"
                    """
                )
            )
            .IsEqualTo(
                Lines(
                    "archive_id|false",
                    "folder_id|false",
                    "kind|true",
                    "number|true",
                    "planner_id|false",
                    "region|true",
                    "reviewer_id|false",
                    "sender_id|false",
                    "tenant_id|true"
                )
            );

        await Assert
            .That(
                await created.Database.RowsAsync(
                    """
                    SELECT conname::text, pg_get_constraintdef(oid)
                    FROM pg_constraint
                    WHERE contype IN ('p', 'f') AND connamespace = 'tph_gen_assoc'::regnamespace
                      AND (conrelid = 'tph_gen_assoc.campaigns'::regclass
                        OR confrelid = 'tph_gen_assoc.campaigns'::regclass)
                    ORDER BY conname::text COLLATE "C"
                    """
                )
            )
            .IsEqualTo(
                Lines(
                    "attachments_tenant_id_campaign_region_campaign_number_fkey|FOREIGN KEY (tenant_id, campaign_region, campaign_number) REFERENCES tph_gen_assoc.campaigns(tenant_id, region, number)",
                    "campaign_notes_tenant_id_campaign_region_campaign_number_fkey|FOREIGN KEY (tenant_id, campaign_region, campaign_number) REFERENCES tph_gen_assoc.campaigns(tenant_id, region, number)",
                    "campaigns_pkey|PRIMARY KEY (tenant_id, region, number)",
                    "campaigns_tenant_id_archive_id_fkey|FOREIGN KEY (tenant_id, archive_id) REFERENCES tph_gen_assoc.folders(tenant_id, id)",
                    "campaigns_tenant_id_folder_id_fkey|FOREIGN KEY (tenant_id, folder_id) REFERENCES tph_gen_assoc.folders(tenant_id, id)",
                    "campaigns_tenant_id_planner_id_fkey|FOREIGN KEY (tenant_id, planner_id) REFERENCES tph_gen_assoc.planners(tenant_id, id)",
                    "campaigns_tenant_id_reviewer_id_fkey|FOREIGN KEY (tenant_id, reviewer_id) REFERENCES tph_gen_assoc.planners(tenant_id, id)",
                    "campaigns_tenant_id_sender_id_fkey|FOREIGN KEY (tenant_id, sender_id) REFERENCES tph_gen_assoc.planners(tenant_id, id)",
                    "email_recipients_tenant_id_campaign_region_campaign_number_fkey|FOREIGN KEY (tenant_id, campaign_region, campaign_number) REFERENCES tph_gen_assoc.campaigns(tenant_id, region, number)",
                    "email_tags_tenant_id_campaign_region_campaign_number_fkey|FOREIGN KEY (tenant_id, campaign_region, campaign_number) REFERENCES tph_gen_assoc.campaigns(tenant_id, region, number)",
                    "reminders_tenant_id_campaign_region_campaign_number_fkey|FOREIGN KEY (tenant_id, campaign_region, campaign_number) REFERENCES tph_gen_assoc.campaigns(tenant_id, region, number)",
                    "sms_recipients_tenant_id_campaign_region_campaign_number_fkey|FOREIGN KEY (tenant_id, campaign_region, campaign_number) REFERENCES tph_gen_assoc.campaigns(tenant_id, region, number)",
                    "sms_tags_tenant_id_campaign_region_campaign_number_fkey|FOREIGN KEY (tenant_id, campaign_region, campaign_number) REFERENCES tph_gen_assoc.campaigns(tenant_id, region, number)"
                )
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASessionSavesAndReadsAHierarchyInTheScriptedTables(SessionApi api)
    {
        await using var created = await CreatedAsync(TorporMappings.AddTo);

        await using var dataSource = new NpgsqlSlimDataSourceBuilder(
            created.Database.ConnectionString
        ).Build();

        await TphGeneratedAssociationScenarios.SaveAndReadBackAsync(dataSource, api);
    }

    [Test]
    public async Task ARoleWithoutCreateOnTheDatabaseRunsAScriptOfPublicTables()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        await using var role = await LoginRole.CreateAsync(empty.DataSource, static name =>
            $"GRANT USAGE, CREATE ON SCHEMA public TO {name}"
        );

        await using var dataSource = new NpgsqlSlimDataSourceBuilder(
            new NpgsqlConnectionStringBuilder(empty.ConnectionString)
            {
                Username = role.Name,
                Password = role.Password,
                Pooling = false,
            }.ConnectionString
        ).Build();

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            ScriptedMappings.PublicSchema
        );

        await using var script = dataSource.CreateCommand(
            factory.GenerateSchemaCreationScript().ToString()
        );

        await script.ExecuteNonQueryAsync();

        await factory.ValidateSchemaAsync();

        await Assert
            .That(
                await empty.RowsAsync(
                    "SELECT has_database_privilege("
                        + $"'{role.Name}', current_database(), 'CREATE')::text"
                )
            )
            .IsEqualTo("false");
    }

    [Test]
    public async Task ADatabaseWithoutPublicRefusesTheFirstTableOfIt()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);

        await empty.ExecuteAsync("DROP SCHEMA public CASCADE");

        var script = Factory(ScriptedMappings.PublicSchema).GenerateSchemaCreationScript();

        var refused = await Assert
            .That(async () => await empty.ExecuteAsync(script.ToString()))
            .Throws<PostgresException>();

        await Assert.That(refused!.SqlState).IsEqualTo(PostgresErrorCodes.InvalidSchemaName);
        await Assert.That(refused.MessageText).IsEqualTo("schema \"public\" does not exist");
    }

    [Test]
    public async Task ASchemaPerTenantRouteValidatesAfterTheScriptRanWithItsSearchPath()
    {
        await using var empty = await EmptyDatabase.CreateAsync(database);
        var schema = PostgreSqlSchemaName.From("tenant_one");
        await using var pool = NpgsqlTenantSchema.CreateDataSource(empty.ConnectionString, schema);
        var tenant = TenantIdentifier.From(Guid.NewGuid());

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(empty.DataSource),
            OrderingMappings.AddTo,
            TenantIsolation.Database(new Route(NpgsqlProvider.Create(pool)))
        );

        await empty.ExecuteAsync(
            $"""
            CREATE SCHEMA {schema.Quoted};
            SET search_path TO {schema.Quoted};
            {factory.GenerateSchemaCreationScript()}
            RESET search_path;
            """
        );

        await factory.ValidateSchemaAsync(tenant);
    }

    private SessionFactory Factory(Action<MappingCatalog> mappings) =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), mappings);

    private async Task<CreatedSchema> CreatedAsync(Action<MappingCatalog> mappings)
    {
        var empty = await EmptyDatabase.CreateAsync(database);

        try
        {
            var factory = SessionFactory.Create(NpgsqlProvider.Create(empty.DataSource), mappings);

            await empty.ExecuteAsync(factory.GenerateSchemaCreationScript().ToString());

            return new CreatedSchema(empty, factory);
        }
        catch
        {
            await empty.DisposeAsync();

            throw;
        }
    }

    private static async Task InsertAsync(SessionFactory factory, Folder folder)
    {
        await using var session = factory.OpenSession();

        session.Add(folder);
        await session.FlushAsync();
    }

    private static string Lines(params IEnumerable<string> lines) => string.Join('\n', lines);

    private sealed record CreatedSchema(EmptyDatabase Database, SessionFactory Factory)
        : IAsyncDisposable
    {
        public ValueTask DisposeAsync() => Database.DisposeAsync();
    }

    private sealed class Route(DatabaseProvider provider) : IMultiTenancyConnectionProvider
    {
        public DatabaseProvider ResolveProvider(TenantIdentifier tenant) => provider;
    }
}
