using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Diagnostics;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.ElementCollections;

/// <summary>
/// Live PostgreSQL 18 scenarios for ADR-0036 element collections using hand-wired
/// <see cref="IEntityPersistence{TEntity, TId, TSnapshot}"/> fixtures (Native AOT clean).
/// A suite inherits these tests with <c>[InheritsTests]</c> and supplies the database.
/// </summary>
public abstract class ElementCollectionScenarios(ScenarioDatabase database)
{
    private static readonly ConditionalWeakTable<ScenarioDatabase, SchemaGate> SchemaGates = new();

    private const string SchemaDdl = """
        CREATE SCHEMA IF NOT EXISTS ec_enums;
        DO $$
        BEGIN
            IF NOT EXISTS (
                SELECT 1
                FROM pg_type t
                JOIN pg_namespace n ON n.oid = t.typnamespace
                WHERE n.nspname = 'ec_enums' AND t.typname = 'ticket_flag'
            ) THEN
                CREATE TYPE ec_enums.ticket_flag AS ENUM ('Urgent', 'Billing', 'Escalated');
            END IF;

            IF NOT EXISTS (
                SELECT 1
                FROM pg_type t
                JOIN pg_namespace n ON n.oid = t.typnamespace
                WHERE n.nspname = 'ec_enums' AND t.typname = 'ticket_region'
            ) THEN
                CREATE TYPE ec_enums.ticket_region AS ENUM ('North', 'South');
            END IF;

            IF NOT EXISTS (
                SELECT 1
                FROM pg_type t
                JOIN pg_namespace n ON n.oid = t.typnamespace
                WHERE n.nspname = 'ec_enums' AND t.typname = 'gen_ticket_flag'
            ) THEN
                CREATE TYPE ec_enums.gen_ticket_flag AS ENUM ('Fast', 'Slow');
            END IF;
        END $$;

        CREATE TABLE IF NOT EXISTS gen_ec_tickets (
            id uuid PRIMARY KEY,
            version integer NOT NULL,
            title text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS gen_ec_ticket_tags (
            ticket_id uuid NOT NULL REFERENCES gen_ec_tickets (id),
            tag text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS gen_ec_ticket_flags (
            ticket_id uuid NOT NULL REFERENCES gen_ec_tickets (id),
            flag ec_enums.gen_ticket_flag NOT NULL
        );
        CREATE TABLE IF NOT EXISTS gen_ec_ticket_allocations (
            ticket_id uuid NOT NULL REFERENCES gen_ec_tickets (id),
            account_code text NOT NULL,
            amount numeric(18, 2) NOT NULL,
            note text NULL
        );

        CREATE TABLE IF NOT EXISTS ec_tickets (
            id uuid PRIMARY KEY,
            title text NOT NULL,
            version integer NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ec_ticket_tags (
            ticket_id uuid NOT NULL REFERENCES ec_tickets (id),
            tag text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ec_ticket_notes (
            ticket_id uuid NOT NULL REFERENCES ec_tickets (id),
            note text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ec_ticket_codes (
            ticket_id uuid NOT NULL REFERENCES ec_tickets (id),
            code text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ec_ticket_string_flags (
            ticket_id uuid NOT NULL REFERENCES ec_tickets (id),
            flag text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ec_ticket_native_flags (
            ticket_id uuid NOT NULL REFERENCES ec_tickets (id),
            flag ec_enums.ticket_flag NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ec_ticket_allocations (
            ticket_id uuid NOT NULL REFERENCES ec_tickets (id),
            account_code text NOT NULL,
            amount numeric(18, 2) NOT NULL,
            note text NULL
        );
        CREATE TABLE IF NOT EXISTS ec_ticket_scores (
            ticket_id uuid NOT NULL REFERENCES ec_tickets (id),
            score integer NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ec_xmin_tickets (
            id uuid PRIMARY KEY,
            title text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ec_xmin_ticket_tags (
            ticket_id uuid NOT NULL REFERENCES ec_xmin_tickets (id),
            tag text NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ec_tenant_tickets (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            title text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS ec_tenant_ticket_tags (
            ticket_id uuid NOT NULL REFERENCES ec_tenant_tickets (id),
            tenant_id uuid NOT NULL,
            tag text NOT NULL
        );

        CREATE TABLE IF NOT EXISTS ec_comp_tickets (
            region ec_enums.ticket_region NOT NULL,
            number integer NOT NULL,
            title text NOT NULL,
            PRIMARY KEY (region, number)
        );
        CREATE TABLE IF NOT EXISTS ec_comp_ticket_tags (
            region ec_enums.ticket_region NOT NULL,
            number integer NOT NULL,
            tag text NOT NULL,
            FOREIGN KEY (region, number) REFERENCES ec_comp_tickets (region, number)
        );
        """;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RoundTripsScalarConvertedEnumComponentDuplicatesAndValueTypeInitialize(
        SessionApi api
    )
    {
        await EnsureSchemaAsync();

        await using var source = ObservedDataSource.Open(
            database,
            "ec-roundtrip",
            null,
            null,
            new CommandLog()
        );
        var factory = CreateFactory(source.DataSource);
        var id = Guid.NewGuid();

        await using (var write = factory.OpenSession())
        {
            var ticket = new Ticket(id, "billing")
            {
                Tags = new[] { "vip", "vip", "priority" },
                Codes = [TagCode.From("abc"), TagCode.From("xyz")],
                StringFlags = [TicketLabel.Urgent, TicketLabel.Billing],
                NativeFlags = [TicketLabel.Escalated, TicketLabel.Urgent],
                Allocations =
                [
                    new Allocation("4000", 12.50m, null),
                    new Allocation("4010", 7.25m, "promo"),
                ],
                Scores = [10, 20, 10],
            };

            write.Add(ticket);
            await write.Flush(api);
        }

        await using (var read = factory.OpenSession())
        {
            var loaded = await read.Get<Ticket, Guid>(api, id);

            await Assert.That(loaded).IsNotNull();
            await Assert.That(Joined(loaded!.Tags)).IsEqualTo("priority,vip,vip");
            await Assert.That(Joined(loaded.Codes.Select(c => c.Value))).IsEqualTo("ABC,XYZ");
            await Assert
                .That(Joined(loaded.StringFlags.Select(f => f.ToString())))
                .IsEqualTo("Billing,Urgent");
            await Assert
                .That(Joined(loaded.NativeFlags.Select(f => f.ToString())))
                .IsEqualTo("Escalated,Urgent");
            await Assert.That(loaded.Allocations.Count).IsEqualTo(2);
            await Assert
                .That(loaded.Allocations.Any(a => a.AccountCode == "4000" && a.Note is null))
                .IsTrue();
            await Assert
                .That(loaded.Allocations.Any(a => a.AccountCode == "4010" && a.Note == "promo"))
                .IsTrue();

            await read.Initialize(api, loaded.Scores);
            await Assert
                .That(Joined(loaded.Scores.Select(s => s.ToString(CultureInfo.InvariantCulture))))
                .IsEqualTo("10,10,20");

            // No-op mutations on empty and non-empty loaded bags leave owner version untouched.
            var startVersion = loaded.Version;

            loaded.Notes.Clear();
            await Assert.That(loaded.Tags.Remove("missing")).IsFalse();
            await read.Flush(api);
            await Assert.That(loaded.Version).IsEqualTo(startVersion);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RejectWritesAllowsRetryAndConcurrencyGuardsCounterAndXmin(SessionApi api)
    {
        await EnsureSchemaAsync();

        var log = new CommandLog();

        await using var source = ObservedDataSource.Open(
            database,
            "ec-concurrency",
            null,
            null,
            log
        );
        var factory = CreateFactory(source.DataSource);
        var ticketId = Guid.NewGuid();
        var xminId = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var ticket = new Ticket(ticketId, "counter") { Tags = ["a"] };
            var xminTicket = new XminTicket(xminId, "xmin") { Tags = ["x"] };

            seed.Add(ticket);
            seed.Add(xminTicket);
            await seed.Flush(api);
        }

        // Counter OptimisticLock(false) does not bump version; OptimisticLock(true) does.
        await using (var s1 = factory.OpenSession())
        await using (var s2 = factory.OpenSession())
        {
            var t1 = (await s1.Get<Ticket, Guid>(api, ticketId))!;
            var t2 = (await s2.Get<Ticket, Guid>(api, ticketId))!;

            t1.Notes.Add("opt-out");
            await s1.Flush(api);
            await Assert.That(t1.Version).IsEqualTo(1);

            t1.Tags.Add("b");
            await s1.Flush(api);
            await Assert.That(t1.Version).IsEqualTo(2);

            t2.Tags.Add("stale");
            await Assert.That(async () => await s2.Flush(api)).Throws<StaleObjectStateException>();
        }

        // Generated xmin version guards element edits and detects concurrent updates.
        await using (var x1 = factory.OpenSession())
        await using (var x2 = factory.OpenSession())
        {
            var a = (await x1.Get<XminTicket, Guid>(api, xminId))!;
            var b = (await x2.Get<XminTicket, Guid>(api, xminId))!;
            var original = a.RowVersion;

            a.Tags.Add("y");
            await x1.Flush(api);
            await Assert.That(a.RowVersion).IsNotEqualTo(original);

            b.Tags.Add("z");
            await Assert.That(async () => await x2.Flush(api)).Throws<StaleObjectStateException>();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UserTransactionRollbackRestoresElementRowsOnStaleOwnerDelete(SessionApi api)
    {
        await EnsureSchemaAsync();

        var factory = CreateFactory(database.DataSource);
        var id = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            var ticket = new Ticket(id, "delete-me") { Tags = ["keep-1", "keep-2"] };

            seed.Add(ticket);
            await seed.Flush(api);
        }

        await using (var other = factory.OpenSession())
        {
            var refreshed = (await other.Get<Ticket, Guid>(api, id))!;

            refreshed.Title = "concurrently-bumped";
            await other.Flush(api);
        }

        await using (var deleting = factory.OpenSession())
        await using (
            var tx =
                api == SessionApi.Sync
                    ? deleting.BeginTransaction()
                    : await deleting.BeginTransactionAsync()
        )
        {
            deleting.Delete(new Ticket(id, "stale", version: 1));

            await Assert
                .That(async () => await deleting.Flush(api))
                .Throws<StaleObjectStateException>();

            if (api == SessionApi.Sync)
            {
                tx.Rollback();
            }
            else
            {
                await tx.RollbackAsync();
            }
        }

        await using var check = factory.OpenSession();
        var surviving = (await check.Get<Ticket, Guid>(api, id))!;

        await Assert.That(Joined(surviving.Tags)).IsEqualTo("keep-1,keep-2");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ReadOnlyRefusesDirtyBagAndRebaselineUnloadsIt(SessionApi api)
    {
        await EnsureSchemaAsync();

        var log = new CommandLog();

        await using var source = ObservedDataSource.Open(database, "ec-readonly", null, null, log);
        var factory = CreateFactory(source.DataSource);
        var id = Guid.NewGuid();

        await using (var seed = factory.OpenSession())
        {
            seed.Add(new Ticket(id, "ro") { Tags = ["db-row"] });
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession();
        var loaded = (await session.Get<Ticket, Guid>(api, id))!;

        session.SetReadOnly(loaded, true);
        loaded.Tags.Add("pre-promotion");

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        var beforePromote = log.Statements.Length;

        session.SetReadOnly(loaded, false);
        loaded.Tags.Add("post-promotion");

        await Assert.That(log.Statements[beforePromote..]).Contains("SELECT");
        await session.Flush(api);

        await using var verify = factory.OpenSession();
        var after = (await verify.Get<Ticket, Guid>(api, id))!;

        await Assert.That(Joined(after.Tags)).IsEqualTo("db-row,post-promotion");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ColumnTenancyScopesSelectDeleteAndInsertAndDatabaseTenancyRoutes(
        SessionApi api
    )
    {
        await EnsureSchemaAsync();

        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();
        var id = Guid.NewGuid();
        var log = new CommandLog();

        await using var source = ObservedDataSource.Open(database, "ec-tenancy", null, null, log);
        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(source.DataSource),
            ElementCollectionCatalog.AddTenantTo,
            TenantIsolation.Column
        );

        await using (var sA = factory.OpenSession(TenantIdentifier.From(tenantA)))
        {
            sA.Add(new TenantTicket(id, tenantA, "mine") { Tags = ["tA"] });
            await sA.Flush(api);
        }

        // Cross-tenant delete cannot touch tenant A's rows.
        await using (var sB = factory.OpenSession(TenantIdentifier.From(tenantB)))
        {
            sB.Delete(new TenantTicket(id, tenantB, "theirs"));

            await Assert.That(async () => await sB.Flush(api)).Throws<StaleObjectStateException>();

            await Assert.That(log.Statements).Contains("\"tenant_id\" =");
        }

        await using (var verify = factory.OpenSession(TenantIdentifier.From(tenantA)))
        {
            var ticket = (await verify.Get<TenantTicket, Guid>(api, id))!;

            await Assert.That(Joined(ticket.Tags)).IsEqualTo("tA");
        }

        // TenantIsolation.Database routes through SessionConnection automatically.
        var schemaA = $"ec_db_{Guid.NewGuid():N}";
        var schemaB = $"ec_db_{Guid.NewGuid():N}";
        var dbTenantA = Guid.NewGuid();
        var dbTenantB = Guid.NewGuid();

        await CreateIsolatedTenantSchemaAsync(schemaA);
        await CreateIsolatedTenantSchemaAsync(schemaB);

        await using var dsA = new NpgsqlSlimDataSourceBuilder(
            $"{database.ConnectionString};Search Path={schemaA}"
        )
            .EnableArrays()
            .Build();
        await using var dsB = new NpgsqlSlimDataSourceBuilder(
            $"{database.ConnectionString};Search Path={schemaB}"
        )
            .EnableArrays()
            .Build();

        var templateProvider = NpgsqlProvider.Create(database.DataSource);
        var routes = new Dictionary<Guid, DatabaseProvider>
        {
            [dbTenantA] = templateProvider with { DataSource = dsA },
            [dbTenantB] = templateProvider with { DataSource = dsB },
        };
        var dbFactory = SessionFactory.Create(
            templateProvider,
            ElementCollectionCatalog.AddTo,
            TenantIsolation.Database(new FixedTenantRoutes(routes))
        );

        try
        {
            var sharedId = Guid.NewGuid();

            await using (var dbA = dbFactory.OpenSession(TenantIdentifier.From(dbTenantA)))
            {
                dbA.Add(new Ticket(sharedId, "db-a") { Tags = ["alpha"] });
                await dbA.Flush(api);
            }

            await using (var dbB = dbFactory.OpenSession(TenantIdentifier.From(dbTenantB)))
            {
                dbB.Add(new Ticket(sharedId, "db-b") { Tags = ["beta"] });
                await dbB.Flush(api);
            }

            await using (var readA = dbFactory.OpenSession(TenantIdentifier.From(dbTenantA)))
            await using (var readB = dbFactory.OpenSession(TenantIdentifier.From(dbTenantB)))
            {
                var a = (await readA.Get<Ticket, Guid>(api, sharedId))!;
                var b = (await readB.Get<Ticket, Guid>(api, sharedId))!;

                await Assert.That(Joined(a.Tags)).IsEqualTo("alpha");
                await Assert.That(Joined(b.Tags)).IsEqualTo("beta");
            }
        }
        finally
        {
            await DropSchemaAsync(schemaA);
            await DropSchemaAsync(schemaB);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CompositeNativeEnumOwnerSupportsBatchSizeAndTrackedAndStatelessFetch(
        SessionApi api
    )
    {
        await EnsureSchemaAsync();

        var log = new CommandLog();

        await using var source = ObservedDataSource.Open(database, "ec-comp-enum", null, null, log);
        var factory = CreateFactory(source.DataSource);
        var k1 = new CompositeTicketKey(TicketRegion.North, Random.Shared.Next(1, 1_000_000));
        var k2 = new CompositeTicketKey(TicketRegion.South, k1.Number);

        await using (var seed = factory.OpenSession())
        {
            seed.Add(new CompositeEnumTicket(k1, "first") { Tags = ["n1", "n2"] });
            seed.Add(new CompositeEnumTicket(k2, "second") { Tags = ["s1"] });
            await seed.Flush(api);
        }

        // BatchSize loads both owners in one cast-unnest query.
        await using (var batched = factory.OpenSession())
        {
            var t1 = (await batched.Get<CompositeEnumTicket, CompositeTicketKey>(api, k1))!;
            var t2 = (await batched.Get<CompositeEnumTicket, CompositeTicketKey>(api, k2))!;
            var start = log.Statements.Length;

            await Assert.That(Joined(t1.Tags)).IsEqualTo("n1,n2");
            await Assert.That(Joined(t2.Tags)).IsEqualTo("s1");

            var delta = log.Statements[start..];

            await Assert.That(delta).Contains("unnest");
            await Assert
                .That(delta.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length)
                .IsEqualTo(1);
        }

        // Tracked Fetch loads in one batch query.
        await using (var tracked = factory.OpenSession())
        {
            var criteria = tracked
                .Query<CompositeEnumTicket>()
                .Fetch(CompositeEnumTicketPersistence.TagsAssociation);
            var list = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

            var found1 = list.Single(x => x.Id == k1);
            var found2 = list.Single(x => x.Id == k2);

            await Assert.That(Joined(found1.Tags)).IsEqualTo("n1,n2");
            await Assert.That(Joined(found2.Tags)).IsEqualTo("s1");
        }

        // Stateless Fetch returns initialized read-only bags; unfetched throws LazyInitializationException.
        await using (var stateless = factory.OpenStatelessSession())
        {
            var unfetchedCriteria = stateless.Query<CompositeEnumTicket>();
            var unfetched =
                api == SessionApi.Sync
                    ? unfetchedCriteria.List()
                    : await unfetchedCriteria.ListAsync();

            await Assert
                .That(() => _ = unfetched[0].Tags.Count)
                .Throws<LazyInitializationException>();

            var fetchedCriteria = stateless
                .Query<CompositeEnumTicket>()
                .Fetch(CompositeEnumTicketPersistence.TagsAssociation);
            var fetched =
                api == SessionApi.Sync ? fetchedCriteria.List() : await fetchedCriteria.ListAsync();

            var item = fetched.Single(x => x.Id == k1);

            await Assert.That(item.Tags.IsReadOnly).IsTrue();
            await Assert.That(Joined(item.Tags)).IsEqualTo("n1,n2");
            await Assert.That(() => item.Tags.Add("nope")).Throws<NotSupportedException>();
        }
    }

    [Test]
    public async Task ValidateSchemaDetectsMissingTableNullableFkAndNativeEnum()
    {
        var schema = $"ec_sv_{Guid.NewGuid():N}";

        await ExecuteAsync(
            $"""
            CREATE SCHEMA "{schema}";
            CREATE TYPE "{schema}".ticket_flag AS ENUM ('Urgent');
            CREATE TABLE "{schema}".ec_tickets (
                id uuid PRIMARY KEY,
                title text NOT NULL,
                version integer NOT NULL
            );
            CREATE TABLE "{schema}".ec_ticket_tags (
                ticket_id uuid NULL,
                tag text NOT NULL
            );
            CREATE TABLE "{schema}".ec_ticket_native_flags (
                ticket_id uuid NOT NULL,
                flag "{schema}".ticket_flag NOT NULL
            );
            """
        );

        try
        {
            await using var ds = new NpgsqlSlimDataSourceBuilder(
                $"{database.ConnectionString};Search Path={schema}"
            )
                .EnableArrays()
                .Build();
            var factory = SessionFactory.Create(
                NpgsqlProvider.Create(ds),
                ElementCollectionCatalog.AddSchemaValidationTo
            );

            var failure = await Assert
                .That(async () => await factory.ValidateSchemaAsync())
                .Throws<SchemaValidationException>();

            var missingElementTables = new[]
            {
                "ec_ticket_notes",
                "ec_ticket_codes",
                "ec_ticket_string_flags",
                "ec_ticket_allocations",
                "ec_ticket_scores",
                "ec_xmin_ticket_tags",
                "ec_tenant_ticket_tags",
                "ec_comp_ticket_tags",
            };

            foreach (var table in missingElementTables)
            {
                await Assert
                    .That(
                        failure!.Mismatches.Any(m =>
                            m.Kind == SchemaMismatchKind.MissingTable && m.Table.Name == table
                        )
                    )
                    .IsTrue();
            }

            await Assert
                .That(
                    failure!.Mismatches.Any(m =>
                        m.Kind == SchemaMismatchKind.ColumnAllowsNull && m.Column == "ticket_id"
                    )
                )
                .IsTrue();
            await Assert
                .That(
                    failure.Mismatches.Any(m =>
                        m.Kind == SchemaMismatchKind.EnumTypeLabels && m.Column == "flag"
                    )
                )
                .IsTrue();
        }
        finally
        {
            await DropSchemaAsync(schema);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ReAddingDeletedInstanceAndClearingUnloadedBagRoundTripRows(SessionApi api)
    {
        await EnsureSchemaAsync();

        var factory = CreateFactory(database.DataSource);
        var id = Guid.NewGuid();

        await using (var session = factory.OpenSession())
        {
            var ticket = new Ticket(id, "re-add") { Tags = ["first", "second"] };

            session.Add(ticket);
            await session.Flush(api);

            session.Delete(ticket);
            await session.Flush(api);

            session.Add(ticket);
            await session.Flush(api);
        }

        await using (var verifyReAdd = factory.OpenSession())
        {
            var loaded = (await verifyReAdd.Get<Ticket, Guid>(api, id))!;

            await Assert.That(Joined(loaded.Tags)).IsEqualTo("first,second");
        }

        // Clearing an unloaded non-empty bag loads first, marks dirty, and deletes rows on flush.
        await using (var clearing = factory.OpenSession())
        {
            var loaded = (await clearing.Get<Ticket, Guid>(api, id))!;

            loaded.Tags.Clear();
            await clearing.Flush(api);
        }

        await using (var verifyCleared = factory.OpenSession())
        {
            var loaded = (await verifyCleared.Get<Ticket, Guid>(api, id))!;

            await Assert.That(loaded.Tags.Count).IsEqualTo(0);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GivingBackAReplacedListWritesItsRowsAgain(SessionApi api)
    {
        await EnsureSchemaAsync();

        var factory = CreateFactory(database.DataSource);
        var id = Guid.NewGuid();

        await using (var session = factory.OpenSession())
        {
            var ticket = new Ticket(id, "given back") { Tags = ["first"] };

            session.Add(ticket);
            await session.Flush(api);

            var first = ticket.Tags;

            ticket.Tags = ["second"];
            await session.Flush(api);

            ticket.Tags = first;
            await session.Flush(api);
        }

        await using var verify = factory.OpenSession();
        var loaded = (await verify.Get<Ticket, Guid>(api, id))!;

        await Assert.That(Joined(loaded.Tags)).IsEqualTo("first");
    }

    [Test]
    public async Task GeneratedClassMappingRoundTripsScalarNativeEnumAndComponentBags()
    {
        await EnsureSchemaAsync();

        await using var source = ObservedDataSource.Open(
            database,
            "gen-ec-roundtrip",
            null,
            null,
            new CommandLog()
        );

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(source.DataSource),
            GeneratedElementCollectionCatalog.AddTo
        );

        var id = Guid.NewGuid();

        await using (var writer = factory.OpenSession())
        {
            var ticket = new GeneratedTicket(id, "generated")
            {
                Tags = ["alpha", "alpha", "beta"],
                Flags = [GeneratedTicketLabel.Fast],
                Allocations =
                [
                    new GeneratedAllocation("A1", 10.50m, null),
                    new GeneratedAllocation("B2", 25.00m, "memo"),
                ],
            };

            writer.Add(ticket);
            await writer.FlushAsync();
        }

        await using (var reader = factory.OpenSession())
        {
            var loaded = (
                await reader
                    .Query<GeneratedTicket>()
                    .Fetch(GeneratedTicketAssociations.Tags)
                    .Fetch(GeneratedTicketAssociations.Flags)
                    .Fetch(GeneratedTicketAssociations.Allocations)
                    .ListAsync()
            ).Single(t => t.Id == id);

            await Assert.That(Joined(loaded.Tags)).IsEqualTo("alpha,alpha,beta");
            await Assert.That(loaded.Flags).Contains(GeneratedTicketLabel.Fast);
            await Assert.That(loaded.Flags.Count).IsEqualTo(1);

            var initialAllocations = loaded
                .Allocations.OrderBy(a => a.AccountCode, StringComparer.Ordinal)
                .ToList();

            await Assert.That(initialAllocations.Count).IsEqualTo(2);
            await Assert.That(initialAllocations[0].AccountCode).IsEqualTo("A1");
            await Assert.That(initialAllocations[0].Amount).IsEqualTo(10.50m);
            await Assert.That(initialAllocations[0].Note).IsNull();
            await Assert.That(initialAllocations[1].AccountCode).IsEqualTo("B2");
            await Assert.That(initialAllocations[1].Amount).IsEqualTo(25.00m);
            await Assert.That(initialAllocations[1].Note).IsEqualTo("memo");

            loaded.Tags.Remove("alpha");
            loaded.Flags.Add(GeneratedTicketLabel.Slow);
            await reader.FlushAsync();
        }

        await using (var verify = factory.OpenSession())
        {
            var loaded = (await verify.GetAsync<GeneratedTicket, Guid>(id))!;

            await Assert.That(Joined(loaded.Tags)).IsEqualTo("alpha,beta");
            await Assert.That(loaded.Flags.Count).IsEqualTo(2);
            await Assert.That(loaded.Flags).Contains(GeneratedTicketLabel.Fast);
            await Assert.That(loaded.Flags).Contains(GeneratedTicketLabel.Slow);
            await Assert.That(loaded.Version).IsEqualTo(2);

            var preservedAllocations = loaded
                .Allocations.OrderBy(a => a.AccountCode, StringComparer.Ordinal)
                .ToList();

            await Assert.That(preservedAllocations.Count).IsEqualTo(2);
            await Assert.That(preservedAllocations[0].AccountCode).IsEqualTo("A1");
            await Assert.That(preservedAllocations[0].Amount).IsEqualTo(10.50m);
            await Assert.That(preservedAllocations[0].Note).IsNull();
            await Assert.That(preservedAllocations[1].AccountCode).IsEqualTo("B2");
            await Assert.That(preservedAllocations[1].Amount).IsEqualTo(25.00m);
            await Assert.That(preservedAllocations[1].Note).IsEqualTo("memo");

            verify.Delete(loaded);
            await verify.FlushAsync();
        }

        await using (var gone = factory.OpenSession())
        {
            await Assert.That(await gone.GetAsync<GeneratedTicket, Guid>(id)).IsNull();
        }
    }

    [Test]
    public async Task GeneratedClassMappingValidatesSchemaForElementTablesAndNativeEnum()
    {
        await EnsureSchemaAsync();

        var schema = $"gen_ec_sv_{Guid.NewGuid():N}";

        await ExecuteAsync(
            $"""
            CREATE SCHEMA "{schema}";
            CREATE TABLE "{schema}".gen_ec_tickets (
                id uuid PRIMARY KEY,
                version integer NOT NULL,
                title text NOT NULL
            );
            CREATE TABLE "{schema}".gen_ec_ticket_tags (
                ticket_id uuid NULL,
                tag text NOT NULL
            );
            CREATE TABLE "{schema}".gen_ec_ticket_flags (
                ticket_id uuid NOT NULL,
                flag ec_enums.gen_ticket_flag NOT NULL
            );
            """
        );

        try
        {
            await using var ds = new NpgsqlSlimDataSourceBuilder(
                $"{database.ConnectionString};Search Path={schema},ec_enums"
            )
                .EnableArrays()
                .Build();

            var factory = SessionFactory.Create(
                NpgsqlProvider.Create(ds),
                GeneratedElementCollectionCatalog.AddTo
            );

            var failure = await Assert
                .That(async () => await factory.ValidateSchemaAsync())
                .Throws<SchemaValidationException>();

            await Assert.That(failure!.Message).Contains("gen_ec_ticket_allocations");
            await Assert.That(failure.Message).Contains("ticket_id");
            await Assert.That(failure.Message).DoesNotContain("gen_ec_ticket_flags");
        }
        finally
        {
            await DropSchemaAsync(schema);
        }
    }

    private static string Joined(IEnumerable<string> values) =>
        string.Join(",", values.Order(StringComparer.Ordinal));

    private static SessionFactory CreateFactory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), ElementCollectionCatalog.AddTo);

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

            await ExecuteAsync(SchemaDdl);
            gate.Ready = true;
        }
        finally
        {
            gate.Lock.Release();
        }
    }

    private Task CreateIsolatedTenantSchemaAsync(string schema) =>
        ExecuteAsync(
            $"""
            CREATE SCHEMA "{schema}";
            CREATE TABLE "{schema}".ec_tickets (
                id uuid PRIMARY KEY,
                title text NOT NULL,
                version integer NOT NULL
            );
            CREATE TABLE "{schema}".ec_ticket_tags (
                ticket_id uuid NOT NULL REFERENCES "{schema}".ec_tickets (id),
                tag text NOT NULL
            );
            CREATE TABLE "{schema}".ec_ticket_notes (
                ticket_id uuid NOT NULL REFERENCES "{schema}".ec_tickets (id),
                note text NOT NULL
            );
            CREATE TABLE "{schema}".ec_ticket_codes (
                ticket_id uuid NOT NULL REFERENCES "{schema}".ec_tickets (id),
                code text NOT NULL
            );
            CREATE TABLE "{schema}".ec_ticket_string_flags (
                ticket_id uuid NOT NULL REFERENCES "{schema}".ec_tickets (id),
                flag text NOT NULL
            );
            CREATE TABLE "{schema}".ec_ticket_native_flags (
                ticket_id uuid NOT NULL REFERENCES "{schema}".ec_tickets (id),
                flag ec_enums.ticket_flag NOT NULL
            );
            CREATE TABLE "{schema}".ec_ticket_allocations (
                ticket_id uuid NOT NULL REFERENCES "{schema}".ec_tickets (id),
                account_code text NOT NULL,
                amount numeric(18, 2) NOT NULL,
                note text NULL
            );
            CREATE TABLE "{schema}".ec_ticket_scores (
                ticket_id uuid NOT NULL REFERENCES "{schema}".ec_tickets (id),
                score integer NOT NULL
            );
            """
        );

    private Task DropSchemaAsync(string schema) =>
        ExecuteAsync($"""DROP SCHEMA IF EXISTS "{schema}" CASCADE;""");

    private async Task ExecuteAsync(string sql)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }

    private sealed class FixedTenantRoutes(IReadOnlyDictionary<Guid, DatabaseProvider> providers)
        : IMultiTenancyConnectionProvider
    {
        public DatabaseProvider ResolveProvider(TenantIdentifier tenant) =>
            providers.TryGetValue(tenant.Value, out var provider)
                ? provider
                : throw new KeyNotFoundException($"No route registered for tenant '{tenant}'.");
    }

    private sealed class SchemaGate
    {
        public SemaphoreSlim Lock { get; } = new(1, 1);

        public volatile bool Ready;
    }
}
