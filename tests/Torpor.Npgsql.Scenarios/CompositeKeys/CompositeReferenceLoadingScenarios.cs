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
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.CompositeKeys;

/// <summary>
/// Real PostgreSQL 18 scenarios (inherited by both JIT and Native AOT test suites) exercising
/// batch and fetch loading of full <c>Reference&lt;TTarget, TKey&gt;</c> members pointing at
/// composite-key targets (issue #96): <c>Initialize</c>/<c>InitializeAsync</c>, criteria
/// <c>Fetch</c>, <c>Get(id, association)</c>, stateless criteria <c>Fetch</c>, shared
/// <c>tenant_id</c> leaves, converted leaves, schema-qualified native-enum leaves with cast
/// <c>unnest</c>, read-only loading, missing targets, and slim data sources without
/// <c>EnableArrays()</c>.
/// </summary>
public abstract class CompositeReferenceLoadingScenarios(ScenarioDatabase database)
{
    private const string CoreDdl = """
        CREATE TABLE comp_ref_groups (
            tenant_id uuid NOT NULL,
            id uuid NOT NULL,
            name text NOT NULL,
            PRIMARY KEY (tenant_id, id)
        );
        CREATE TABLE comp_ref_desks (
            id uuid PRIMARY KEY,
            label text NOT NULL,
            primary_tenant_id uuid NOT NULL,
            primary_group_id uuid NOT NULL,
            secondary_tenant_id uuid NULL,
            secondary_group_id uuid NULL,
            FOREIGN KEY (primary_tenant_id, primary_group_id)
                REFERENCES comp_ref_groups (tenant_id, id),
            FOREIGN KEY (secondary_tenant_id, secondary_group_id)
                REFERENCES comp_ref_groups (tenant_id, id)
        );
        CREATE TABLE comp_ref_seats (
            tenant_id uuid NOT NULL,
            id uuid NOT NULL,
            label text NOT NULL,
            group_id uuid NOT NULL,
            PRIMARY KEY (tenant_id, id),
            FOREIGN KEY (tenant_id, group_id)
                REFERENCES comp_ref_groups (tenant_id, id)
        );
        """;

    private const string ConvertedDdl = """
        CREATE TABLE comp_ref_converted_targets (
            tenant_id uuid NOT NULL,
            code text NOT NULL,
            title text NOT NULL,
            PRIMARY KEY (tenant_id, code)
        );
        CREATE TABLE comp_ref_converted_owners (
            id uuid PRIMARY KEY,
            target_tenant_id uuid NOT NULL,
            target_code text NOT NULL,
            FOREIGN KEY (target_tenant_id, target_code)
                REFERENCES comp_ref_converted_targets (tenant_id, code)
        );
        """;

    private const string EnumDdl = """
        CREATE TABLE comp_ref_enum_targets (
            status comp_ref_enum_schema."OrderStatus" NOT NULL,
            seq integer NOT NULL,
            note text NOT NULL,
            PRIMARY KEY (status, seq)
        );
        CREATE TABLE comp_ref_enum_owners (
            id uuid PRIMARY KEY,
            target_status comp_ref_enum_schema."OrderStatus" NOT NULL,
            target_seq integer NOT NULL,
            FOREIGN KEY (target_status, target_seq)
                REFERENCES comp_ref_enum_targets (status, seq)
        );
        """;

    private const string EnumCollectionDdl = """
        CREATE TABLE comp_ref_enum_parents (
            status comp_ref_enum_schema."OrderStatus" NOT NULL,
            seq integer NOT NULL,
            note text NOT NULL,
            PRIMARY KEY (status, seq)
        );
        CREATE TABLE comp_ref_enum_items (
            id uuid PRIMARY KEY,
            parent_status comp_ref_enum_schema."OrderStatus" NOT NULL,
            parent_seq integer NOT NULL,
            label text NOT NULL,
            FOREIGN KEY (parent_status, parent_seq)
                REFERENCES comp_ref_enum_parents (status, seq)
        );
        """;

    private const string ScopedDdl = """
        CREATE TABLE comp_ref_scoped_targets (
            region text NOT NULL,
            seq integer NOT NULL,
            tenant_id uuid NOT NULL,
            name text NOT NULL,
            PRIMARY KEY (region, seq)
        );
        CREATE TABLE comp_ref_scoped_owners (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            target_region text NOT NULL,
            target_seq integer NOT NULL
        );
        """;

    private const string MultiEnumDdl = """
        CREATE TABLE comp_ref_multi_enum_targets (
            seq integer NOT NULL,
            status comp_ref_enum_schema."OrderStatus" NOT NULL,
            mood comp_ref_enum_schema.mood NOT NULL,
            note text NOT NULL,
            PRIMARY KEY (seq, status, mood)
        );
        CREATE TABLE comp_ref_multi_enum_owners (
            id uuid PRIMARY KEY,
            target_seq integer NOT NULL,
            target_status comp_ref_enum_schema."OrderStatus" NOT NULL,
            target_mood comp_ref_enum_schema.mood NOT NULL,
            FOREIGN KEY (target_seq, target_status, target_mood)
                REFERENCES comp_ref_multi_enum_targets (seq, status, mood)
        );
        """;

    private const string EnumScopedDdl = """
        CREATE TABLE comp_ref_enum_scoped_targets (
            status comp_ref_enum_schema."OrderStatus" NOT NULL,
            seq integer NOT NULL,
            tenant_id uuid NOT NULL,
            note text NOT NULL,
            PRIMARY KEY (status, seq)
        );
        CREATE TABLE comp_ref_enum_scoped_owners (
            id uuid PRIMARY KEY,
            tenant_id uuid NOT NULL,
            target_status comp_ref_enum_schema."OrderStatus" NOT NULL,
            target_seq integer NOT NULL
        );
        """;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializeLoadsZeroOneAndDeduplicatedMultipleCompositeKeysAndSkipsNulls(
        SessionApi api
    )
    {
        await using var schema = await CompositeRefSchema.CreateAsync(database, CoreDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var statements = new CapturedStatements();
        var factory = CoreFactory(dataSource, statements);

        var (tenantA, tenantB) = (Guid.NewGuid(), Guid.NewGuid());
        var sharedGroupId = Guid.NewGuid();
        var (desk1, desk2, desk3) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(dataSource, tenantA, sharedGroupId, "Alpha");
        await SeedGroupAsync(dataSource, tenantB, sharedGroupId, "Beta");
        await SeedDeskAsync(
            dataSource,
            desk1,
            "D1",
            tenantA,
            sharedGroupId,
            tenantB,
            sharedGroupId
        );

        await SeedDeskAsync(dataSource, desk2, "D2", tenantA, sharedGroupId, null, null);
        await SeedDeskAsync(dataSource, desk3, "D3", tenantB, sharedGroupId, null, null);

        // Two distinct missing keys across three owners deduplicate into one unnest SELECT.
        await using (var session = factory.OpenSession())
        {
            var query = session.Query<CompRefDesk>().OrderBy(CompRefDeskColumns.Label);
            var desks = api == SessionApi.Async ? await query.ListAsync() : query.List();

            statements.Clear();
            await session.Initialize(api, desks, CompRefDeskAssociations.PrimaryGroup);

            var selects = statements.ExecutedCommands("SELECT");

            await Assert.That(selects).HasSingleItem();
            await Assert.That(selects[0]).Contains("IN (SELECT * FROM unnest(");
            await Assert.That(desks[0].PrimaryGroup.Target.Name).IsEqualTo("Alpha");

            await Assert
                .That(ReferenceEquals(desks[0].PrimaryGroup.Target, desks[1].PrimaryGroup.Target))
                .IsTrue();

            await Assert.That(desks[2].PrimaryGroup.Target.Name).IsEqualTo("Beta");

            // Already tracked: zero statements for primary, and secondary skips null references.
            statements.Clear();
            await session.Initialize(api, desks, CompRefDeskAssociations.PrimaryGroup);
            await Assert.That(statements.ExecutedCommands("SELECT")).IsEmpty();

            // Only null secondary references: zero statements.
            await session.Initialize(
                api,
                [desks[1], desks[2]],
                CompRefDeskAssociations.SecondaryGroup
            );

            await Assert.That(statements.ExecutedCommands("SELECT")).IsEmpty();

            await session.Initialize(api, desks, CompRefDeskAssociations.SecondaryGroup);
            await Assert.That(statements.ExecutedCommands("SELECT")).IsEmpty();
            await Assert.That(desks[0].SecondaryGroup.Target.Name).IsEqualTo("Beta");
            await Assert.That(desks[1].SecondaryGroup.HasValue).IsFalse();
            await Assert.That(desks[2].SecondaryGroup.HasValue).IsFalse();
        }

        // Single missing key uses scalar SelectById rather than unnest.
        await using (var session = factory.OpenSession())
        {
            var desk = (await session.Get<CompRefDesk, Guid>(api, desk1))!;

            statements.Clear();
            await session.Initialize(api, desk, CompRefDeskAssociations.PrimaryGroup);

            var selects = statements.ExecutedCommands("SELECT");

            await Assert.That(selects).HasSingleItem();
            await Assert.That(selects[0]).DoesNotContain("unnest(");
            await Assert.That(desk.PrimaryGroup.Target.Name).IsEqualTo("Alpha");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializeMissingTargetLeavesFieldsUnloadedAndTracksNothingOutsideTx(
        SessionApi api
    )
    {
        await using var schema = await CompositeRefSchema.CreateAsync(database, CoreDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var statements = new CapturedStatements();
        var factory = CoreFactory(dataSource, statements);

        var (tenant, existingId, missingId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (desk1, desk2) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(dataSource, tenant, existingId, "Existing");
        await SeedDeskAsync(dataSource, desk1, "D1", tenant, existingId, null, null);
        await SeedDeskAsync(dataSource, desk2, "D2", tenant, existingId, null, null);

        await using var session = factory.OpenSession();
        var query = session.Query<CompRefDesk>().OrderBy(CompRefDeskColumns.Label);
        var desks = api == SessionApi.Async ? await query.ListAsync() : query.List();

        desks[1].ReassignPrimary(new CompRefGroupKey(tenant, missingId));

        await Assert
            .That(async () =>
                await session.Initialize(api, desks, CompRefDeskAssociations.PrimaryGroup)
            )
            .Throws<ObjectNotFoundException>();

        await Assert.That(desks[0].PrimaryGroup.IsLoaded).IsFalse();
        await Assert.That(desks[1].PrimaryGroup.IsLoaded).IsFalse();

        // Outside an explicit transaction, the existing target was discarded with staging, so
        // initializing desk 0 must issue a SELECT.
        statements.Clear();
        await session.Initialize(api, desks[0], CompRefDeskAssociations.PrimaryGroup);
        await Assert.That(statements.ExecutedCommands("SELECT")).HasSingleItem();
        await Assert.That(desks[0].PrimaryGroup.Target.Name).IsEqualTo("Existing");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializeMissingTargetInsideTxWritesNoFieldsAndKeepsTxUsable(SessionApi api)
    {
        await using var schema = await CompositeRefSchema.CreateAsync(database, CoreDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var statements = new CapturedStatements();
        var factory = CoreFactory(dataSource, statements);

        var (tenant, existingId, missingId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var (desk1, desk2) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(dataSource, tenant, existingId, "Existing");
        await SeedDeskAsync(dataSource, desk1, "D1", tenant, existingId, null, null);
        await SeedDeskAsync(dataSource, desk2, "D2", tenant, existingId, null, null);

        await using var session = factory.OpenSession();
        await using var tx = await session.Begin(api);

        var query = session.Query<CompRefDesk>().OrderBy(CompRefDeskColumns.Label);
        var desks = api == SessionApi.Async ? await query.ListAsync() : query.List();

        desks[1].ReassignPrimary(new CompRefGroupKey(tenant, missingId));

        await Assert
            .That(async () =>
                await session.Initialize(api, desks, CompRefDeskAssociations.PrimaryGroup)
            )
            .Throws<ObjectNotFoundException>();

        await Assert.That(desks[0].PrimaryGroup.IsLoaded).IsFalse();
        await Assert.That(desks[1].PrimaryGroup.IsLoaded).IsFalse();

        // Inside an explicit transaction, the existing row stayed tracked and the transaction
        // remains usable, so initializing desk 0 hits the identity map with zero SQL.
        statements.Clear();
        await session.Initialize(api, desks[0], CompRefDeskAssociations.PrimaryGroup);
        await Assert.That(statements.ExecutedCommands("SELECT")).IsEmpty();
        await Assert.That(desks[0].PrimaryGroup.Target.Name).IsEqualTo("Existing");

        // Restore desk 1's valid key before committing so auto-flush passes the FK constraint.
        desks[1].ReassignPrimary(new CompRefGroupKey(tenant, existingId));
        await tx.Commit(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TenantScopedCompositeKeyTargetIsIsolatedInInitializeAndStatelessFetch(
        SessionApi api
    )
    {
        await using var schema = await CompositeRefSchema.CreateAsync(database, ScopedDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            static catalog =>
            {
                catalog.Add<
                    CompRefScopedTargetPersistence,
                    CompRefScopedTarget,
                    CompRefScopedKey,
                    CompRefScopedTargetSnapshot
                >();
                catalog.Add<
                    CompRefScopedOwnerPersistence,
                    CompRefScopedOwner,
                    Guid,
                    CompRefScopedOwnerSnapshot
                >();
            },
            TenantIsolation.Column
        );

        var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());
        var (ownerMine1, ownerMine2, ownerLeak) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await using (
            var insertTargets = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_scoped_targets (region, seq, tenant_id, name)
                VALUES ('us', 1, $1, 'Mine 1'), ('us', 2, $1, 'Mine 2'), ('eu', 9, $2, 'Theirs 9')
                """
            )
        )
        {
            insertTargets.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = mine });
            insertTargets.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = theirs });
            await insertTargets.ExecuteNonQueryAsync();
        }

        await using (
            var insertOwners = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_scoped_owners (id, tenant_id, target_region, target_seq)
                VALUES ($2, $1, 'us', 1), ($3, $1, 'us', 2), ($4, $1, 'eu', 9)
                """
            )
        )
        {
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = mine });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = ownerMine1 });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = ownerMine2 });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = ownerLeak });
            await insertOwners.ExecuteNonQueryAsync();
        }

        // Visible targets in the opening tenant load cleanly via unnest with trailing tenant parameter.
        await using (var session = factory.OpenSession(TenantIdentifier.From(mine)))
        {
            var query = session
                .Query<CompRefScopedOwner>()
                .Where(
                    Restrictions.Or(
                        CompRefScopedOwnerColumns.Id.Eq(ownerMine1),
                        CompRefScopedOwnerColumns.Id.Eq(ownerMine2)
                    )
                );

            var owners = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await session.Initialize(api, owners, CompRefScopedOwnerAssociations.Target);

            var byId = owners.ToDictionary(owner => owner.Id);

            await Assert.That(byId[ownerMine1].Target.Target.Name).IsEqualTo("Mine 1");
            await Assert.That(byId[ownerMine2].Target.Target.Name).IsEqualTo("Mine 2");

            // A reference pointing at another tenant's row is invisible and throws ObjectNotFoundException.
            var leak = (await session.Get<CompRefScopedOwner, Guid>(api, ownerLeak))!;

            await Assert
                .That(async () =>
                    await session.Initialize(api, leak, CompRefScopedOwnerAssociations.Target)
                )
                .Throws<ObjectNotFoundException>()
                .WithMessageContaining("visible to this session (tenant '")
                .And.WithMessageContaining(mine.ToString());
        }

        // Mix a visible owner and a foreign-tenant owner in one >=2 distinct-key Initialize batch.
        await using (var session = factory.OpenSession(TenantIdentifier.From(mine)))
        {
            var query = session
                .Query<CompRefScopedOwner>()
                .Where(
                    Restrictions.Or(
                        CompRefScopedOwnerColumns.Id.Eq(ownerMine1),
                        CompRefScopedOwnerColumns.Id.Eq(ownerLeak)
                    )
                );

            var owners = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await Assert
                .That(async () =>
                    await session.Initialize(api, owners, CompRefScopedOwnerAssociations.Target)
                )
                .Throws<ObjectNotFoundException>()
                .WithMessageContaining("visible to this session (tenant '")
                .And.WithMessageContaining(mine.ToString())
                .And.WithMessageContaining("Region = eu, Seq = 9");

            await Assert.That(owners.All(owner => !owner.Target.IsLoaded)).IsTrue();
        }

        await using (var stateless = factory.OpenStatelessSession(TenantIdentifier.From(mine)))
        {
            var visible = stateless
                .Query<CompRefScopedOwner>()
                .Where(
                    Restrictions.Or(
                        CompRefScopedOwnerColumns.Id.Eq(ownerMine1),
                        CompRefScopedOwnerColumns.Id.Eq(ownerMine2)
                    )
                )
                .Fetch(CompRefScopedOwnerAssociations.Target);

            var owners = api == SessionApi.Async ? await visible.ListAsync() : visible.List();

            await Assert.That(owners).Count().IsEqualTo(2);
            await Assert.That(owners.All(owner => owner.Target.IsLoaded)).IsTrue();

            // Mix a visible owner and a foreign-tenant owner in one >=2 distinct-key stateless Fetch.
            var mixed = stateless
                .Query<CompRefScopedOwner>()
                .Where(
                    Restrictions.Or(
                        CompRefScopedOwnerColumns.Id.Eq(ownerMine1),
                        CompRefScopedOwnerColumns.Id.Eq(ownerLeak)
                    )
                )
                .Fetch(CompRefScopedOwnerAssociations.Target);

            await Assert
                .That(async () => api == SessionApi.Async ? await mixed.ListAsync() : mixed.List())
                .Throws<ObjectNotFoundException>()
                .WithMessageContaining("visible to this session (tenant '")
                .And.WithMessageContaining(mine.ToString())
                .And.WithMessageContaining("Region = eu, Seq = 9");

            var hidden = stateless
                .Query<CompRefScopedOwner>()
                .Where(CompRefScopedOwnerColumns.Id.Eq(ownerLeak))
                .Fetch(CompRefScopedOwnerAssociations.Target);

            await Assert
                .That(async () =>
                    api == SessionApi.Async ? await hidden.ListAsync() : hidden.List()
                )
                .Throws<ObjectNotFoundException>()
                .WithMessageContaining("visible to this session (tenant '")
                .And.WithMessageContaining(mine.ToString());
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InitializeSupportsSharedTenantLeafAndReadOnlyEntities(SessionApi api)
    {
        await using var schema = await CompositeRefSchema.CreateAsync(database, CoreDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var factory = CoreFactory(dataSource);

        var (tenantA, tenantB) = (Guid.NewGuid(), Guid.NewGuid());
        var sharedGroupId = Guid.NewGuid();
        var (seatA, seatB) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(dataSource, tenantA, sharedGroupId, "TenantA");
        await SeedGroupAsync(dataSource, tenantB, sharedGroupId, "TenantB");
        await SeedSeatAsync(dataSource, tenantA, seatA, "A1", sharedGroupId);
        await SeedSeatAsync(dataSource, tenantB, seatB, "B1", sharedGroupId);

        // Initialize uses the session's DefaultReadOnly (ADR-0032, Decision 5), not the owner's
        // query-level SetReadOnly flag.
        await using (var session = factory.OpenSession())
        {
            session.DefaultReadOnly = true;

            var query = session.Query<CompRefSeat>().OrderBy(CompRefSeatColumns.Label);
            var seats = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await session.Initialize(api, seats, CompRefSeatAssociations.Group);

            await Assert.That(seats[0].Group.Target.Name).IsEqualTo("TenantA");
            await Assert.That(seats[1].Group.Target.Name).IsEqualTo("TenantB");
            await Assert.That(session.IsReadOnly(seats[0])).IsTrue();
            await Assert.That(session.IsReadOnly(seats[0].Group.Target)).IsTrue();
            await Assert.That(session.IsReadOnly(seats[1].Group.Target)).IsTrue();
        }

        await using (var session = factory.OpenSession())
        {
            var query = session
                .Query<CompRefSeat>()
                .OrderBy(CompRefSeatColumns.Label)
                .SetReadOnly(true);
            var seats = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await session.Initialize(api, seats, CompRefSeatAssociations.Group);

            await Assert.That(session.IsReadOnly(seats[0])).IsTrue();
            await Assert.That(session.IsReadOnly(seats[0].Group.Target)).IsFalse();
            await Assert.That(session.IsReadOnly(seats[1].Group.Target)).IsFalse();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaFetchGetWithFetchAndStatelessFetchLoadCompositeTargets(SessionApi api)
    {
        await using var schema = await CompositeRefSchema.CreateAsync(database, CoreDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var statements = new CapturedStatements();
        var factory = CoreFactory(dataSource, statements);

        var (tenantA, tenantB) = (Guid.NewGuid(), Guid.NewGuid());
        var sharedGroupId = Guid.NewGuid();
        var (desk1, desk2, desk3) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(dataSource, tenantA, sharedGroupId, "Alpha");
        await SeedGroupAsync(dataSource, tenantB, sharedGroupId, "Beta");
        await SeedDeskAsync(
            dataSource,
            desk1,
            "D1",
            tenantA,
            sharedGroupId,
            tenantB,
            sharedGroupId
        );

        await SeedDeskAsync(dataSource, desk2, "D2", tenantA, sharedGroupId, null, null);
        await SeedDeskAsync(dataSource, desk3, "D3", tenantB, sharedGroupId, null, null);

        // Tracked criteria Fetch (read-only) loads both primary and nullable secondary references.
        await using (var session = factory.OpenSession())
        {
            statements.Clear();

            var query = session
                .Query<CompRefDesk>()
                .OrderBy(CompRefDeskColumns.Label)
                .SetReadOnly(true)
                .Fetch(CompRefDeskAssociations.PrimaryGroup)
                .Fetch(CompRefDeskAssociations.SecondaryGroup);

            var desks = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await Assert.That(desks[0].PrimaryGroup.Target.Name).IsEqualTo("Alpha");

            await Assert
                .That(ReferenceEquals(desks[0].PrimaryGroup.Target, desks[1].PrimaryGroup.Target))
                .IsTrue();

            await Assert.That(desks[2].PrimaryGroup.Target.Name).IsEqualTo("Beta");

            await Assert
                .That(ReferenceEquals(desks[0].SecondaryGroup.Target, desks[2].PrimaryGroup.Target))
                .IsTrue();

            await Assert.That(desks[1].SecondaryGroup.HasValue).IsFalse();
            await Assert.That(session.IsReadOnly(desks[0].PrimaryGroup.Target)).IsTrue();
            await Assert.That(statements.ExecutedCommands("SELECT")).Count().IsEqualTo(2);
        }

        // Get(id, association) loads the composite target in two statements.
        await using (var session = factory.OpenSession())
        {
            statements.Clear();

            var desk = (await session.Get(api, desk1, CompRefDeskAssociations.PrimaryGroup))!;

            await Assert.That(desk.PrimaryGroup.Target.Name).IsEqualTo("Alpha");
            await Assert.That(statements.ExecutedCommands("SELECT")).Count().IsEqualTo(2);
        }

        // Stateless criteria Fetch shares one target instance per key inside the call, never across calls.
        await using (var stateless = factory.OpenStatelessSession())
        {
            statements.Clear();

            var query = stateless
                .Query<CompRefDesk>()
                .OrderBy(CompRefDeskColumns.Label)
                .Fetch(CompRefDeskAssociations.PrimaryGroup);

            var first = api == SessionApi.Async ? await query.ListAsync() : query.List();
            var second = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await Assert.That(first[0].PrimaryGroup.Target.Name).IsEqualTo("Alpha");

            await Assert
                .That(ReferenceEquals(first[0].PrimaryGroup.Target, first[1].PrimaryGroup.Target))
                .IsTrue();

            await Assert.That(first[2].PrimaryGroup.Target.Name).IsEqualTo("Beta");

            await Assert
                .That(ReferenceEquals(first[0].PrimaryGroup.Target, second[0].PrimaryGroup.Target))
                .IsFalse();

            var selects = statements.ExecutedCommands("SELECT");

            await Assert.That(selects).Count().IsEqualTo(4);
            await Assert.That(selects[1]).Contains("IN (SELECT * FROM unnest(");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ConvertedLeafCompositeKeyLoadsViaInitializeFetchAndStateless(SessionApi api)
    {
        await using var schema = await CompositeRefSchema.CreateAsync(database, ConvertedDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var factory = SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
        {
            catalog.Add<
                CompRefConvertedTargetPersistence,
                CompRefConvertedTarget,
                CompRefConvertedKey,
                CompRefConvertedTargetSnapshot
            >();
            catalog.Add<
                CompRefConvertedOwnerPersistence,
                CompRefConvertedOwner,
                Guid,
                CompRefConvertedOwnerSnapshot
            >();
        });

        var (tenantA, tenantB) = (Guid.NewGuid(), Guid.NewGuid());
        var (owner1, owner2) = (Guid.NewGuid(), Guid.NewGuid());

        await using (
            var insertTargets = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_converted_targets (tenant_id, code, title)
                VALUES ($1, 'MAT', 'Maths A'), ($2, 'MAT', 'Maths B')
                """
            )
        )
        {
            insertTargets.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantA });
            insertTargets.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantB });
            await insertTargets.ExecuteNonQueryAsync();
        }

        await using (
            var insertOwners = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_converted_owners (id, target_tenant_id, target_code)
                VALUES ($3, $1, 'MAT'), ($4, $2, 'MAT')
                """
            )
        )
        {
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantA });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantB });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = owner1 });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = owner2 });
            await insertOwners.ExecuteNonQueryAsync();
        }

        await using (var session = factory.OpenSession())
        {
            var query = session.Query<CompRefConvertedOwner>();
            var owners = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await session.Initialize(api, owners, CompRefConvertedOwnerAssociations.Target);

            var byId = owners.ToDictionary(owner => owner.Id);

            await Assert.That(byId[owner1].Target.Target.Title).IsEqualTo("Maths A");
            await Assert.That(byId[owner2].Target.Target.Title).IsEqualTo("Maths B");
        }

        await using (var session = factory.OpenSession())
        {
            var query = session
                .Query<CompRefConvertedOwner>()
                .Fetch(CompRefConvertedOwnerAssociations.Target);

            var owners = api == SessionApi.Async ? await query.ListAsync() : query.List();
            var byId = owners.ToDictionary(owner => owner.Id);

            await Assert.That(byId[owner1].Target.Target.Title).IsEqualTo("Maths A");
            await Assert.That(byId[owner2].Target.Target.Title).IsEqualTo("Maths B");
        }

        await using (var session = factory.OpenSession())
        {
            var owner = (await session.Get(api, owner1, CompRefConvertedOwnerAssociations.Target))!;

            await Assert.That(owner.Target.Target.Title).IsEqualTo("Maths A");
        }

        await using (var stateless = factory.OpenStatelessSession())
        {
            var query = stateless
                .Query<CompRefConvertedOwner>()
                .Fetch(CompRefConvertedOwnerAssociations.Target);

            var owners = api == SessionApi.Async ? await query.ListAsync() : query.List();
            var byId = owners.ToDictionary(owner => owner.Id);

            await Assert.That(byId[owner1].Target.Target.Title).IsEqualTo("Maths A");
            await Assert.That(byId[owner2].Target.Target.Title).IsEqualTo("Maths B");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NativeEnumLeafCompositeKeyCastsUnnestAndLoadsEveryPath(SessionApi api)
    {
        await EnsureEnumSchemaAsync(database);
        await using var schema = await CompositeRefSchema.CreateAsync(database, EnumDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var statements = new CapturedStatements();
        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            static catalog =>
            {
                catalog.Add<
                    CompRefEnumTargetPersistence,
                    CompRefEnumTarget,
                    CompRefEnumKey,
                    CompRefEnumTargetSnapshot
                >();
                catalog.Add<
                    CompRefEnumOwnerPersistence,
                    CompRefEnumOwner,
                    Guid,
                    CompRefEnumOwnerSnapshot
                >();
            },
            TenantIsolation.None,
            new SessionDiagnostics { LoggerFactory = statements }
        );

        var (owner1, owner2) = (Guid.NewGuid(), Guid.NewGuid());

        await using (
            var insertTargets = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_enum_targets (status, seq, note)
                VALUES ('Pending', 1, 'first'), ('Active', 2, 'second')
                """
            )
        )
        {
            await insertTargets.ExecuteNonQueryAsync();
        }

        await using (
            var insertOwners = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_enum_owners (id, target_status, target_seq)
                VALUES ($1, 'Pending', 1), ($2, 'Active', 2)
                """
            )
        )
        {
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = owner1 });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = owner2 });
            await insertOwners.ExecuteNonQueryAsync();
        }

        // Single key via Get(id, association) uses SelectById.
        await using (var session = factory.OpenSession())
        {
            var owner = (await session.Get(api, owner1, CompRefEnumOwnerAssociations.Target))!;

            await Assert.That(owner.Target.Target.Note).IsEqualTo("first");
        }

        // Two distinct keys via Initialize emit cast unnest.
        await using (var session = factory.OpenSession())
        {
            var query = session.Query<CompRefEnumOwner>();
            var owners = api == SessionApi.Async ? await query.ListAsync() : query.List();

            statements.Clear();
            await session.Initialize(api, owners, CompRefEnumOwnerAssociations.Target);

            var selects = statements.ExecutedCommands("SELECT");

            await Assert.That(selects).HasSingleItem();

            await Assert
                .That(selects[0])
                .Contains("SELECT \"v\".\"c0\"::\"comp_ref_enum_schema\".\"OrderStatus\"");

            var byId = owners.ToDictionary(owner => owner.Id);

            await Assert.That(byId[owner1].Target.Target.Note).IsEqualTo("first");
            await Assert.That(byId[owner2].Target.Target.Note).IsEqualTo("second");
        }

        // Two distinct keys via tracked criteria Fetch emit cast unnest.
        await using (var session = factory.OpenSession())
        {
            statements.Clear();

            var query = session
                .Query<CompRefEnumOwner>()
                .Fetch(CompRefEnumOwnerAssociations.Target);

            var owners = api == SessionApi.Async ? await query.ListAsync() : query.List();
            var byId = owners.ToDictionary(owner => owner.Id);

            await Assert.That(byId[owner1].Target.Target.Note).IsEqualTo("first");
            await Assert.That(byId[owner2].Target.Target.Note).IsEqualTo("second");

            await Assert
                .That(statements.ExecutedCommands("SELECT")[1])
                .Contains("SELECT \"v\".\"c0\"::\"comp_ref_enum_schema\".\"OrderStatus\"");
        }

        // Two distinct keys via stateless criteria Fetch also emit cast unnest.
        await using (var stateless = factory.OpenStatelessSession())
        {
            statements.Clear();

            var query = stateless
                .Query<CompRefEnumOwner>()
                .Fetch(CompRefEnumOwnerAssociations.Target);

            var owners = api == SessionApi.Async ? await query.ListAsync() : query.List();
            var byId = owners.ToDictionary(owner => owner.Id);

            await Assert.That(byId[owner1].Target.Target.Note).IsEqualTo("first");
            await Assert.That(byId[owner2].Target.Target.Note).IsEqualTo("second");

            await Assert
                .That(statements.ExecutedCommands("SELECT")[1])
                .Contains("SELECT \"v\".\"c0\"::\"comp_ref_enum_schema\".\"OrderStatus\"");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task MultiLeafMixedCastCompositeKeyAlignsSlicesAndCasts(SessionApi api)
    {
        await EnsureEnumSchemaAsync(database);
        await using var schema = await CompositeRefSchema.CreateAsync(database, MultiEnumDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var statements = new CapturedStatements();

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            static catalog =>
            {
                catalog.Add<
                    CompRefMultiEnumTargetPersistence,
                    CompRefMultiEnumTarget,
                    CompRefMultiEnumKey,
                    CompRefMultiEnumTargetSnapshot
                >();
                catalog.Add<
                    CompRefMultiEnumOwnerPersistence,
                    CompRefMultiEnumOwner,
                    Guid,
                    CompRefMultiEnumOwnerSnapshot
                >();
            },
            TenantIsolation.None,
            new SessionDiagnostics { LoggerFactory = statements }
        );

        var (owner1, owner2) = (Guid.NewGuid(), Guid.NewGuid());

        await using (
            var insertTargets = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_multi_enum_targets (seq, status, mood, note)
                VALUES (1, 'Pending', 'Calm', 'one'), (2, 'Active', 'Focused', 'two')
                """
            )
        )
        {
            await insertTargets.ExecuteNonQueryAsync();
        }

        await using (
            var insertOwners = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_multi_enum_owners (id, target_seq, target_status, target_mood)
                VALUES ($1, 1, 'Pending', 'Calm'), ($2, 2, 'Active', 'Focused')
                """
            )
        )
        {
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = owner1 });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = owner2 });
            await insertOwners.ExecuteNonQueryAsync();
        }

        await using (var session = factory.OpenSession())
        {
            statements.Clear();

            var query = session
                .Query<CompRefMultiEnumOwner>()
                .Fetch(CompRefMultiEnumOwnerAssociations.Target);

            var owners = api == SessionApi.Async ? await query.ListAsync() : query.List();
            var byId = owners.ToDictionary(owner => owner.Id);

            await Assert.That(byId[owner1].Target.Target.Note).IsEqualTo("one");
            await Assert.That(byId[owner2].Target.Target.Note).IsEqualTo("two");

            await Assert
                .That(statements.ExecutedCommands("SELECT")[1])
                .Contains(
                    "SELECT \"v\".\"c0\", \"v\".\"c1\"::\"comp_ref_enum_schema\".\"OrderStatus\", \"v\".\"c2\"::\"comp_ref_enum_schema\".\"mood\""
                );
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NativeEnumLeafCompositeKeyRespectsTenantIsolationAndMissingTargets(
        SessionApi api
    )
    {
        await EnsureEnumSchemaAsync(database);
        await using var schema = await CompositeRefSchema.CreateAsync(database, EnumScopedDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var statements = new CapturedStatements();

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            static catalog =>
            {
                catalog.Add<
                    CompRefEnumScopedTargetPersistence,
                    CompRefEnumScopedTarget,
                    CompRefEnumKey,
                    CompRefEnumScopedTargetSnapshot
                >();
                catalog.Add<
                    CompRefEnumScopedOwnerPersistence,
                    CompRefEnumScopedOwner,
                    Guid,
                    CompRefEnumScopedOwnerSnapshot
                >();
            },
            TenantIsolation.Column,
            new SessionDiagnostics { LoggerFactory = statements }
        );

        var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());
        var (ownerMine, ownerLeak, ownerMissing) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await using (
            var insertTargets = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_enum_scoped_targets (status, seq, tenant_id, note)
                VALUES ('Pending', 1, $1, 'Mine'), ('Active', 2, $2, 'Theirs')
                """
            )
        )
        {
            insertTargets.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = mine });
            insertTargets.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = theirs });
            await insertTargets.ExecuteNonQueryAsync();
        }

        await using (
            var insertOwners = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_enum_scoped_owners (id, tenant_id, target_status, target_seq)
                VALUES ($2, $1, 'Pending', 1), ($3, $1, 'Active', 2), ($4, $1, 'Closed', 99)
                """
            )
        )
        {
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = mine });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = ownerMine });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = ownerLeak });
            insertOwners.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = ownerMissing });
            await insertOwners.ExecuteNonQueryAsync();
        }

        // Positive load of a visible target succeeds under tenant isolation.
        await using (var session = factory.OpenSession(TenantIdentifier.From(mine)))
        {
            var mineOwner = (await session.Get<CompRefEnumScopedOwner, Guid>(api, ownerMine))!;

            await session.Initialize(api, mineOwner, CompRefEnumScopedOwnerAssociations.Target);
            await Assert.That(mineOwner.Target.Target.Note).IsEqualTo("Mine");
        }

        // Mixed visible + cross-tenant owners fail with tenant-scoped ObjectNotFoundException.
        await using (var session = factory.OpenSession(TenantIdentifier.From(mine)))
        {
            statements.Clear();

            var query = session
                .Query<CompRefEnumScopedOwner>()
                .Where(
                    Restrictions.Or(
                        CompRefEnumScopedOwnerColumns.Id.Eq(ownerMine),
                        CompRefEnumScopedOwnerColumns.Id.Eq(ownerLeak)
                    )
                )
                .OrderBy(CompRefEnumScopedOwnerColumns.Id)
                .Fetch(CompRefEnumScopedOwnerAssociations.Target);

            await Assert
                .That(async () => api == SessionApi.Async ? await query.ListAsync() : query.List())
                .Throws<ObjectNotFoundException>()
                .WithMessageContaining("visible to this session (tenant '")
                .And.WithMessageContaining(mine.ToString())
                .And.WithMessageContaining("Status = Active, Seq = 2");

            await Assert
                .That(statements.ExecutedCommands("SELECT")[1])
                .Contains("SELECT \"v\".\"c0\"::\"comp_ref_enum_schema\".\"OrderStatus\"");

            await Assert
                .That(statements.ExecutedCommands("SELECT")[1])
                .Contains("AND \"tenant_id\" = $3");
        }

        // Missing target row throws ObjectNotFoundException without loading any owner.
        await using (var session = factory.OpenSession(TenantIdentifier.From(mine)))
        {
            var query = session
                .Query<CompRefEnumScopedOwner>()
                .Where(
                    Restrictions.Or(
                        CompRefEnumScopedOwnerColumns.Id.Eq(ownerMine),
                        CompRefEnumScopedOwnerColumns.Id.Eq(ownerMissing)
                    )
                )
                .OrderBy(CompRefEnumScopedOwnerColumns.Id);

            var owners = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await Assert
                .That(async () =>
                    await session.Initialize(api, owners, CompRefEnumScopedOwnerAssociations.Target)
                )
                .Throws<ObjectNotFoundException>()
                .WithMessageContaining("Status = Closed, Seq = 99");

            await Assert.That(owners.All(owner => !owner.Target.IsLoaded)).IsTrue();
        }

        // Stateless Fetch respects tenant isolation on cast unnest batches as well.
        await using (var stateless = factory.OpenStatelessSession(TenantIdentifier.From(mine)))
        {
            var visible = stateless
                .Query<CompRefEnumScopedOwner>()
                .Where(CompRefEnumScopedOwnerColumns.Id.Eq(ownerMine))
                .Fetch(CompRefEnumScopedOwnerAssociations.Target);

            var loaded = api == SessionApi.Async ? await visible.ListAsync() : visible.List();

            await Assert.That(loaded).Count().IsEqualTo(1);
            await Assert.That(loaded[0].Target.Target.Note).IsEqualTo("Mine");

            statements.Clear();

            var mixed = stateless
                .Query<CompRefEnumScopedOwner>()
                .Where(
                    Restrictions.Or(
                        CompRefEnumScopedOwnerColumns.Id.Eq(ownerMine),
                        CompRefEnumScopedOwnerColumns.Id.Eq(ownerLeak)
                    )
                )
                .OrderBy(CompRefEnumScopedOwnerColumns.Id)
                .Fetch(CompRefEnumScopedOwnerAssociations.Target);

            await Assert
                .That(async () => api == SessionApi.Async ? await mixed.ListAsync() : mixed.List())
                .Throws<ObjectNotFoundException>()
                .WithMessageContaining("visible to this session (tenant '")
                .And.WithMessageContaining(mine.ToString())
                .And.WithMessageContaining("Status = Active, Seq = 2");

            await Assert
                .That(statements.ExecutedCommands("SELECT")[1])
                .Contains("SELECT \"v\".\"c0\"::\"comp_ref_enum_schema\".\"OrderStatus\"");

            await Assert
                .That(statements.ExecutedCommands("SELECT")[1])
                .Contains("AND \"tenant_id\" = $3");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NativeEnumLeafCompositeOwnerLoadsBatchedAndFetchedCollections(SessionApi api)
    {
        await EnsureEnumSchemaAsync(database);
        await using var schema = await CompositeRefSchema.CreateAsync(database, EnumCollectionDdl);
        await using var dataSource = schema.OpenSlimWithArrays();
        var statements = new CapturedStatements();

        var factory = SessionFactory.Create(
            NpgsqlProvider.Create(dataSource),
            static catalog =>
            {
                catalog.Add<
                    CompRefEnumParentPersistence,
                    CompRefEnumParent,
                    CompRefEnumKey,
                    CompRefEnumParentSnapshot
                >();
                catalog.Add<
                    CompRefEnumItemPersistence,
                    CompRefEnumItem,
                    Guid,
                    CompRefEnumItemSnapshot
                >();
            },
            TenantIsolation.None,
            new SessionDiagnostics { LoggerFactory = statements }
        );

        var (item1, item2, item3) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await using (
            var insertParents = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_enum_parents (status, seq, note)
                VALUES ('Pending', 1, 'A'), ('Active', 2, 'B')
                """
            )
        )
        {
            await insertParents.ExecuteNonQueryAsync();
        }

        await using (
            var insertItems = dataSource.CreateCommand(
                """
                INSERT INTO comp_ref_enum_items (id, parent_status, parent_seq, label)
                VALUES ($1, 'Pending', 1, 'p1'), ($2, 'Pending', 1, 'p2'), ($3, 'Active', 2, 'a1')
                """
            )
        )
        {
            insertItems.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = item1 });
            insertItems.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = item2 });
            insertItems.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = item3 });
            await insertItems.ExecuteNonQueryAsync();
        }

        // BatchSize(4) lazy initialization loads both parents' collections in one cast-unnest SELECT.
        await using (var session = factory.OpenSession())
        {
            var query = session.Query<CompRefEnumParent>().OrderBy(CompRefEnumParentColumns.Note);

            var parents = api == SessionApi.Async ? await query.ListAsync() : query.List();

            statements.Clear();
            await session.Initialize(api, parents[0].Items);

            var selects = statements.ExecutedCommands("SELECT");

            await Assert.That(selects).HasSingleItem();

            await Assert
                .That(selects[0])
                .Contains("SELECT \"v\".\"c0\"::\"comp_ref_enum_schema\".\"OrderStatus\"");

            await Assert
                .That(string.Join(",", parents[0].Items.Select(item => item.Label).Order()))
                .IsEqualTo("p1,p2");

            await Assert
                .That(string.Join(",", parents[1].Items.Select(item => item.Label)))
                .IsEqualTo("a1");
        }

        // Tracked criteria Fetch uses cast unnest and reads native-enum FK columns back via GetString.
        await using (var session = factory.OpenSession())
        {
            statements.Clear();

            var query = session
                .Query<CompRefEnumParent>()
                .OrderBy(CompRefEnumParentColumns.Note)
                .Fetch(CompRefEnumParentAssociations.Items);

            var parents = api == SessionApi.Async ? await query.ListAsync() : query.List();
            var selects = statements.ExecutedCommands("SELECT");

            await Assert.That(selects).Count().IsEqualTo(2);

            await Assert
                .That(selects[1])
                .Contains("SELECT \"v\".\"c0\"::\"comp_ref_enum_schema\".\"OrderStatus\"");

            await Assert
                .That(string.Join(",", parents[0].Items.Select(item => item.Label).Order()))
                .IsEqualTo("p1,p2");

            await Assert
                .That(string.Join(",", parents[1].Items.Select(item => item.Label)))
                .IsEqualTo("a1");
        }

        // Stateless criteria Fetch also uses cast unnest and reads native-enum FK columns cleanly.
        await using (var stateless = factory.OpenStatelessSession())
        {
            statements.Clear();

            var query = stateless
                .Query<CompRefEnumParent>()
                .OrderBy(CompRefEnumParentColumns.Note)
                .Fetch(CompRefEnumParentAssociations.Items);

            var parents = api == SessionApi.Async ? await query.ListAsync() : query.List();
            var selects = statements.ExecutedCommands("SELECT");

            await Assert.That(selects).Count().IsEqualTo(2);

            await Assert
                .That(selects[1])
                .Contains("SELECT \"v\".\"c0\"::\"comp_ref_enum_schema\".\"OrderStatus\"");

            await Assert
                .That(string.Join(",", parents[0].Items.Select(item => item.Label).Order()))
                .IsEqualTo("p1,p2");

            await Assert
                .That(string.Join(",", parents[1].Items.Select(item => item.Label)))
                .IsEqualTo("a1");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SlimDataSourceWithoutEnableArraysLoadsOneKeyAndFailsInvalidCastForTwo(
        SessionApi api
    )
    {
        await using var schema = await CompositeRefSchema.CreateAsync(database, CoreDdl);
        await using var dataSource = schema.OpenSlimWithoutArrays();
        var factory = CoreFactory(dataSource);

        var tenant = Guid.NewGuid();
        var (group1, group2) = (Guid.NewGuid(), Guid.NewGuid());
        var (desk1, desk2) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(dataSource, tenant, group1, "One");
        await SeedGroupAsync(dataSource, tenant, group2, "Two");
        await SeedDeskAsync(dataSource, desk1, "D1", tenant, group1, null, null);
        await SeedDeskAsync(dataSource, desk2, "D2", tenant, group2, null, null);

        // One distinct composite key uses SelectById and works without EnableArrays().
        await using (var session = factory.OpenSession())
        {
            var desk = (await session.Get<CompRefDesk, Guid>(api, desk1))!;

            await session.Initialize(api, desk, CompRefDeskAssociations.PrimaryGroup);
            await Assert.That(desk.PrimaryGroup.Target.Name).IsEqualTo("One");
        }

        // Two distinct composite keys bind arrays and fail with InvalidCastException, matching single-key SelectByKeys.
        await using (var session = factory.OpenSession())
        {
            var query = session.Query<CompRefDesk>().OrderBy(CompRefDeskColumns.Label);
            var desks = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await Assert
                .That(async () =>
                    await session.Initialize(api, desks, CompRefDeskAssociations.PrimaryGroup)
                )
                .ThrowsExactly<InvalidCastException>();
        }

        await using (var stateless = factory.OpenStatelessSession())
        {
            var query = stateless
                .Query<CompRefDesk>()
                .OrderBy(CompRefDeskColumns.Label)
                .Fetch(CompRefDeskAssociations.PrimaryGroup);

            await Assert
                .That(async () => api == SessionApi.Async ? await query.ListAsync() : query.List())
                .ThrowsExactly<InvalidCastException>();
        }
    }

    private static SessionFactory CoreFactory(
        NpgsqlDataSource dataSource,
        CapturedStatements? statements = null
    )
    {
        var provider = NpgsqlProvider.Create(dataSource);

        return statements is null
            ? SessionFactory.Create(provider, RegisterCore)
            : SessionFactory.Create(
                provider,
                RegisterCore,
                TenantIsolation.None,
                new SessionDiagnostics { LoggerFactory = statements }
            );
    }

    private static void RegisterCore(MappingCatalog catalog)
    {
        catalog.Add<CompRefGroupPersistence, CompRefGroup, CompRefGroupKey, CompRefGroupSnapshot>();
        catalog.Add<CompRefDeskPersistence, CompRefDesk, Guid, CompRefDeskSnapshot>();
        catalog.Add<CompRefSeatPersistence, CompRefSeat, CompRefSeatKey, CompRefSeatSnapshot>();
    }

    private static async Task EnsureEnumSchemaAsync(ScenarioDatabase database)
    {
        await using var cmd = database.DataSource.CreateCommand(
            """
            BEGIN;
            SELECT pg_advisory_xact_lock(96000096);
            CREATE SCHEMA IF NOT EXISTS comp_ref_enum_schema;
            DO $$
            BEGIN
                IF NOT EXISTS (
                    SELECT 1
                    FROM pg_type t
                    JOIN pg_namespace n ON n.oid = t.typnamespace
                    WHERE n.nspname = 'comp_ref_enum_schema' AND t.typname = 'OrderStatus'
                ) THEN
                    CREATE TYPE comp_ref_enum_schema."OrderStatus" AS ENUM ('Pending', 'Active', 'Closed');
                END IF;
                IF NOT EXISTS (
                    SELECT 1
                    FROM pg_type t
                    JOIN pg_namespace n ON n.oid = t.typnamespace
                    WHERE n.nspname = 'comp_ref_enum_schema' AND t.typname = 'mood'
                ) THEN
                    CREATE TYPE comp_ref_enum_schema.mood AS ENUM ('Calm', 'Focused');
                END IF;
            END $$;
            COMMIT;
            """
        );

        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task SeedGroupAsync(
        NpgsqlDataSource dataSource,
        Guid tenantId,
        Guid id,
        string name
    )
    {
        await using var cmd = dataSource.CreateCommand(
            "INSERT INTO comp_ref_groups (tenant_id, id, name) VALUES ($1, $2, $3)"
        );

        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantId });
        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = name });
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task SeedDeskAsync(
        NpgsqlDataSource dataSource,
        Guid id,
        string label,
        Guid primaryTenant,
        Guid primaryGroup,
        Guid? secondaryTenant,
        Guid? secondaryGroup
    )
    {
        await using var cmd = dataSource.CreateCommand(
            """
            INSERT INTO comp_ref_desks
                (id, label, primary_tenant_id, primary_group_id, secondary_tenant_id, secondary_group_id)
            VALUES ($1, $2, $3, $4, $5, $6)
            """
        );

        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = label });
        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = primaryTenant });
        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = primaryGroup });
        cmd.Parameters.Add(
            secondaryTenant is { } tenant
                ? new NpgsqlParameter<Guid> { TypedValue = tenant }
                : new NpgsqlParameter
                {
                    Value = DBNull.Value,
                    NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid,
                }
        );

        cmd.Parameters.Add(
            secondaryGroup is { } group
                ? new NpgsqlParameter<Guid> { TypedValue = group }
                : new NpgsqlParameter
                {
                    Value = DBNull.Value,
                    NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Uuid,
                }
        );

        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task SeedSeatAsync(
        NpgsqlDataSource dataSource,
        Guid tenantId,
        Guid id,
        string label,
        Guid groupId
    )
    {
        await using var cmd = dataSource.CreateCommand(
            "INSERT INTO comp_ref_seats (tenant_id, id, label, group_id) VALUES ($1, $2, $3, $4)"
        );

        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenantId });
        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        cmd.Parameters.Add(new NpgsqlParameter<string> { TypedValue = label });
        cmd.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = groupId });
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class CompositeRefSchema(ScenarioDatabase database, string name)
        : IAsyncDisposable
    {
        public static async Task<CompositeRefSchema> CreateAsync(
            ScenarioDatabase database,
            string ddl
        )
        {
            var name = $"comp_ref_{Guid.NewGuid():N}";
            var escaped = $"\"{name}\"";

            await using var cmd = database.DataSource.CreateCommand(
                $"BEGIN; CREATE SCHEMA {escaped}; SET LOCAL search_path TO {escaped}, public; {ddl} COMMIT;"
            );

            await cmd.ExecuteNonQueryAsync();

            return new CompositeRefSchema(database, name);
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
        private readonly ConcurrentQueue<(int EventId, string Statement)> _entries = new();

        public void Clear()
        {
            while (_entries.TryDequeue(out _)) { }
        }

        public IReadOnlyList<string> ExecutedCommands(string prefix) =>
            [
                .. _entries
                    .Where(entry =>
                        entry.EventId == TorporDiagnostics.StatementExecutedEventId
                        && entry.Statement.StartsWith(prefix, StringComparison.Ordinal)
                    )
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
                if (state is not IReadOnlyList<KeyValuePair<string, object?>> pairs)
                {
                    return;
                }

                foreach (var pair in pairs)
                {
                    if (pair.Key == "Statement" && pair.Value is string text)
                    {
                        owner._entries.Enqueue((eventId.Id, text));

                        break;
                    }
                }
            }
        }
    }
}
