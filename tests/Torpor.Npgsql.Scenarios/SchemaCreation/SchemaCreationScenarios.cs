using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Ordering.Persistence;
using Torpor.Npgsql.MultiTenancy;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Inheritance.Associations;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;

namespace Torpor.Npgsql.Scenarios.SchemaCreation;

/// <summary>
/// <see cref="SessionFactory.GenerateSchemaCreationScript"/> (ADR-0040) against a real PostgreSQL:
/// the script runs on an empty database, validation then finds nothing, and the keys and indexes,
/// which validation does not compare, are read from the catalog and compared with lists written by
/// hand. A suite inherits them with <c>[InheritsTests]</c>, so they run under JIT and Native AOT.
/// </summary>
public abstract class SchemaCreationScenarios(ScenarioDatabase database)
{
    private const string SampleScript = """
        CREATE TABLE "customers" (
            "id" uuid NOT NULL,
            "name" text NOT NULL,
            CONSTRAINT "customers_pkey" PRIMARY KEY ("id")
        );
        CREATE TABLE "order_lines" (
            "id" uuid NOT NULL,
            "description" text NOT NULL,
            "quantity" integer NOT NULL,
            "order_id" uuid NOT NULL,
            CONSTRAINT "order_lines_pkey" PRIMARY KEY ("id")
        );
        CREATE TABLE "orders" (
            "id" uuid NOT NULL,
            "number" text NOT NULL,
            "status" text NOT NULL,
            "notes" text,
            "placed_at" timestamp with time zone,
            "version" integer NOT NULL,
            "total_amount" numeric NOT NULL,
            "total_currency" text NOT NULL,
            "customer_id" uuid,
            CONSTRAINT "orders_pkey" PRIMARY KEY ("id")
        );
        ALTER TABLE "orders" ADD CONSTRAINT "orders_status_enum_check" CHECK ("status" IN ('draft', 'placed'));
        ALTER TABLE "order_lines" ADD CONSTRAINT "order_lines_order_id_fkey" FOREIGN KEY ("order_id") REFERENCES "orders" ("id");
        ALTER TABLE "orders" ADD CONSTRAINT "orders_customer_id_fkey" FOREIGN KEY ("customer_id") REFERENCES "customers" ("id");
        CREATE INDEX "order_lines_order_id_idx" ON "order_lines" ("order_id");

        """;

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

    [Test]
    public async Task TheSampleScriptIsThisTextAndBuildingItOpensNoConnection()
    {
        await using var unreachable = NpgsqlDataSource.Create(
            "Host=127.0.0.1;Port=1;Username=nobody;Database=nothing"
        );

        var script = SessionFactory
            .Create(NpgsqlProvider.Create(unreachable), OrderingMappings.AddTo)
            .GenerateSchemaCreationScript();

        await Assert.That(script.ToString()).IsEqualTo(SampleScript.ReplaceLineEndings("\n"));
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
    public async Task TheFlatMappingsLeaveNoEntityOutButTheHierarchies()
    {
        var registry = new MappingCatalog();
        var flat = new MappingCatalog();

        TorporMappings.AddTo(registry);
        FlatScenarioMappings.AddTo(flat);

        var refusal = await Assert
            .That(() => Factory(TorporMappings.AddTo).GenerateSchemaCreationScript())
            .Throws<InvalidOperationException>();

        var scriptScenarios = $"{typeof(Specimen).Namespace}.";

        var missing = EntityNames(registry)
            .Except(EntityNames(flat))
            .Where(name => !name.StartsWith(scriptScenarios, StringComparison.Ordinal))
            .Where(name =>
                !refusal!.Message.Contains($"'{name}' is the root", StringComparison.Ordinal)
            )
            .Order(StringComparer.Ordinal);

        await Assert.That(Lines(missing)).IsEqualTo("");
    }

    [Test]
    public async Task EveryMappingOfTheScenariosButTheHierarchiesValidates()
    {
        var registry = new MappingCatalog();

        TorporMappings.AddTo(registry);

        await using var blank = await EmptyDatabase.CreateAsync(database);

        var flat = SessionFactory.Create(
            NpgsqlProvider.Create(blank.DataSource),
            FlatScenarioMappings.AddTo
        );

        // The enum columns of the tables the flat registry has: validating an empty database names
        // them all.
        var missing = await Assert
            .That(() => flat.ValidateSchemaAsync())
            .Throws<SchemaValidationException>();

        var tables = missing!.Mismatches.Select(mismatch => mismatch.Table).ToHashSet();

        await using var created = await CreatedAsync(catalog =>
        {
            FlatScenarioMappings.AddTo(catalog);

            foreach (
                var column in registry.EnumColumns.Where(column => tables.Contains(column.Table))
            )
            {
                catalog.AddEnumColumn(column);
            }
        });

        await created.Factory.ValidateSchemaAsync();
    }

    [Test]
    public async Task TheWholeRegistryIsRefusedForItsHierarchiesAlone()
    {
        var refusal = await Assert
            .That(() => Factory(TorporMappings.AddTo).GenerateSchemaCreationScript())
            .Throws<InvalidOperationException>();

        var lines = refusal!.Message.Split('\n');

        // The header and one line per hierarchy of the assembly.
        await Assert.That(lines.Length).IsGreaterThan(1);

        await Assert
            .That(
                lines
                    .Skip(1)
                    .All(line =>
                        line.Contains("is the root of a class hierarchy", StringComparison.Ordinal)
                    )
            )
            .IsTrue();
    }

    [Test]
    public async Task AHierarchyWithAssociationsIsRefusedAndNothingIsScripted()
    {
        var refusal = await Assert
            .That(() => Factory(FleetSchema.Register).GenerateSchemaCreationScript())
            .Throws<InvalidOperationException>();

        await Assert
            .That(refusal!.Message)
            .Contains(
                $"- Entity '{typeof(Vehicle).FullName}' is the root of a class hierarchy, which the script does not support yet."
            );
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

    private static List<string> EntityNames(MappingCatalog catalog)
    {
        var names = new List<string>();

        foreach (var model in catalog.Models)
        {
            if (model is not null)
            {
                names.Add(model.EntityName);
            }
        }

        return names;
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
