using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Publishing.Classes;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.CompositeKeys;

/// <summary>
/// Composite primary keys as one value object (ADR-0026) against a real PostgreSQL: tenant-first
/// keys with client-assigned UUID v7 ids and a natural text leaf, composite foreign keys that share
/// the tenant column, both collection forms, row versions by <c>xmin</c>, locks, whole-key criteria
/// and batched loads. A suite inherits them with <c>[InheritsTests]</c> and supplies the database,
/// so they run under JIT and Native AOT.
/// </summary>
public abstract class CompositeKeyScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE SCHEMA IF NOT EXISTS campus;
        CREATE TABLE IF NOT EXISTS campus.class_groups (
            tenant_id uuid NOT NULL, id uuid NOT NULL, name text NOT NULL,
            PRIMARY KEY (tenant_id, id)
        );
        CREATE TABLE IF NOT EXISTS campus.subjects (
            tenant_id uuid NOT NULL, code text NOT NULL, title text NOT NULL,
            PRIMARY KEY (tenant_id, code)
        );
        CREATE TABLE IF NOT EXISTS campus.seats (
            tenant_id uuid NOT NULL, id uuid NOT NULL, label text NOT NULL,
            class_group_id uuid NOT NULL, subject_code text NULL,
            PRIMARY KEY (tenant_id, id),
            FOREIGN KEY (tenant_id, class_group_id) REFERENCES campus.class_groups (tenant_id, id),
            FOREIGN KEY (tenant_id, subject_code) REFERENCES campus.subjects (tenant_id, code)
        );
        CREATE TABLE IF NOT EXISTS campus.staff_links (
            tenant_id uuid NOT NULL, id uuid NOT NULL, role text NOT NULL,
            class_group_id uuid NOT NULL,
            PRIMARY KEY (tenant_id, id),
            FOREIGN KEY (tenant_id, class_group_id) REFERENCES campus.class_groups (tenant_id, id)
        );
        CREATE TABLE IF NOT EXISTS campus.notes (
            id uuid PRIMARY KEY, text text NOT NULL,
            group_tenant_id uuid NULL, group_id uuid NULL,
            FOREIGN KEY (group_tenant_id, group_id) REFERENCES campus.class_groups (tenant_id, id)
        );
        """;

    private const string LockNotAvailable = "55P03";

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ClientAssignedKeysInsertTheWholeGraphInOneFlush(SessionApi api)
    {
        var tenant = Guid.CreateVersion7();
        var group = new ClassGroup(new ClassGroupKey(tenant, Guid.CreateVersion7()), "Class A");
        var subject = new Subject(new SubjectKey(tenant, "MAT"), "Maths");
        var seat = new Seat(new SeatKey(tenant, Guid.CreateVersion7()), "A1");
        var link = new StaffLink(new StaffLinkKey(tenant, Guid.CreateVersion7()), "tutor");

        seat.SeatIn(group);
        seat.Study(subject);
        group.Seats.Add(seat);
        group.Staff.Add(link);

        await using var session = Factory(database.DataSource).OpenSession();

        session.Add(subject);
        session.Add(group);
        await session.Flush(api);

        await Assert.That(group.Version).IsNotEqualTo(0u);
        await Assert
            .That(
                await ScalarAsync<string>(
                    "SELECT subject_code FROM campus.seats WHERE tenant_id = $1 AND id = $2",
                    tenant,
                    seat.Id.Id
                )
            )
            .IsEqualTo("MAT");
        await Assert
            .That(
                await ScalarAsync<Guid>(
                    "SELECT class_group_id FROM campus.staff_links WHERE tenant_id = $1 AND id = $2",
                    tenant,
                    link.Id.Id
                )
            )
            .IsEqualTo(group.Id.Id);

        await using var reader = Factory(database.DataSource).OpenSession();
        var read = await reader.Get<Seat, SeatKey>(api, seat.Id);

        await Assert.That(read!.ClassGroupId).IsEqualTo(group.Id);
        await Assert.That(read.SubjectId).IsEqualTo(subject.Id);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AKeyOfAnotherTenantInASharedColumnIsRefusedAndNothingIsWritten(SessionApi api)
    {
        // Both tenants have the natural key "MAT" and a group of the same local id, so the foreign
        // keys would accept a row that silently points at its own tenant's rows instead.
        var (first, second) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        var group = Guid.CreateVersion7();

        await SeedGroupAsync(first, group, "first");
        await SeedGroupAsync(second, group, "second");
        await ExecuteAsync(
            "INSERT INTO campus.subjects (tenant_id, code, title) VALUES ($1, 'MAT', 'Maths'), ($2, 'MAT', 'Maths')",
            first,
            second
        );

        var seat = new Seat(new SeatKey(first, Guid.CreateVersion7()), "A1");

        seat.SeatIn(new ClassGroupKey(first, group));
        seat.Study(new SubjectKey(second, "MAT"));

        await using (var session = Factory(database.DataSource).OpenSession())
        {
            session.Add(seat);

            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("tenant_id");
        }

        var link = new StaffLink(new StaffLinkKey(second, Guid.CreateVersion7()), "tutor");

        await using (var session = Factory(database.DataSource).OpenSession())
        {
            var owner = (
                await session.Get<ClassGroup, ClassGroupKey>(api, new ClassGroupKey(first, group))
            )!;

            owner.Staff.Add(link);

            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("tenant_id");
        }

        await Assert
            .That(
                await ScalarAsync<long>(
                    "SELECT count(*) FROM campus.seats WHERE id = $1",
                    seat.Id.Id
                )
            )
            .IsEqualTo(0L);
        await Assert
            .That(
                await ScalarAsync<long>(
                    "SELECT count(*) FROM campus.staff_links WHERE id = $1",
                    link.Id.Id
                )
            )
            .IsEqualTo(0L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheSameLocalIdUnderTwoTenantsAreTwoRows(SessionApi api)
    {
        var id = Guid.CreateVersion7();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(first, id, "first");
        await SeedGroupAsync(second, id, "second");

        // Deleting a group loads its collections, and both groups are tracked: one batched statement.
        await using var dataSource = new NpgsqlSlimDataSourceBuilder(database.ConnectionString)
            .EnableArrays()
            .Build();

        await using var session = Factory(dataSource).OpenSession();
        var one = (
            await session.Get<ClassGroup, ClassGroupKey>(api, new ClassGroupKey(first, id))
        )!;
        var two = (
            await session.Get<ClassGroup, ClassGroupKey>(api, new ClassGroupKey(second, id))
        )!;

        await Assert.That(one.Name).IsEqualTo("first");
        await Assert.That(two.Name).IsEqualTo("second");

        session.Delete(one);
        await session.Flush(api);

        await Assert.That(await GroupsOfAsync(id)).IsEqualTo(1L);
        await Assert
            .That(
                await ScalarAsync<string>("SELECT name FROM campus.class_groups WHERE id = $1", id)
            )
            .IsEqualTo("second");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASeatChangesOnlyItsOwnReferenceColumns(SessionApi api)
    {
        var (tenant, group, seat) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(tenant, group, "Class A");
        await ExecuteAsync(
            "INSERT INTO campus.subjects VALUES ($1, 'MAT', 'Maths'), ($1, 'CHE', 'Chemistry')",
            tenant
        );
        await ExecuteAsync(
            "INSERT INTO campus.seats VALUES ($1, $2, 'A1', $3, 'MAT')",
            tenant,
            seat,
            group
        );

        await using var session = Factory(database.DataSource).OpenSession();
        var found = (await session.Get<Seat, SeatKey>(api, new SeatKey(tenant, seat)))!;
        var chemistry = (
            await session.Get<Subject, SubjectKey>(api, new SubjectKey(tenant, "CHE"))
        )!;

        found.Study(chemistry);
        await session.Flush(api);

        await Assert
            .That(
                await ScalarAsync<string>(
                    "SELECT subject_code FROM campus.seats WHERE tenant_id = $1 AND id = $2",
                    tenant,
                    seat
                )
            )
            .IsEqualTo("CHE");

        found.StudyNothing();
        await session.Flush(api);

        await Assert
            .That(
                await ScalarAsync<string?>(
                    "SELECT subject_code FROM campus.seats WHERE tenant_id = $1 AND id = $2",
                    tenant,
                    seat
                )
            )
            .IsNull();
        await Assert
            .That(
                await ScalarAsync<Guid>(
                    "SELECT class_group_id FROM campus.seats WHERE tenant_id = $1 AND id = $2",
                    tenant,
                    seat
                )
            )
            .IsEqualTo(group);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARivalsWriteMakesTheOwnersXminStaleForTheWholeKey(SessionApi api)
    {
        var (tenant, id) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(tenant, id, "loaded");

        await using var session = Factory(database.DataSource).OpenSession();
        var group = (
            await session.Get<ClassGroup, ClassGroupKey>(api, new ClassGroupKey(tenant, id))
        )!;

        await ExecuteAsync(
            "UPDATE campus.class_groups SET name = 'rival' WHERE tenant_id = $1 AND id = $2",
            tenant,
            id
        );

        group.Rename("mine");

        await Assert.That(async () => await session.Flush(api)).Throws<StaleObjectStateException>();
        await Assert
            .That(
                await ScalarAsync<string>(
                    "SELECT name FROM campus.class_groups WHERE tenant_id = $1 AND id = $2",
                    tenant,
                    id
                )
            )
            .IsEqualTo("rival");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALockedGetLocksTheRowOfItsTenantOnly(SessionApi api)
    {
        var id = Guid.CreateVersion7();
        var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(mine, id, "mine");
        await SeedGroupAsync(theirs, id, "theirs");

        await using var held = await HeldLock.AcquireAsync(
            database.DataSource,
            async (connection, transaction) =>
            {
                await using var command = new NpgsqlCommand(
                    "SELECT id FROM campus.class_groups WHERE tenant_id = $1 AND id = $2 FOR UPDATE",
                    connection,
                    transaction
                );

                command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = theirs });
                command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

                await command.ExecuteScalarAsync();
            }
        );

        await using var session = Factory(database.DataSource).OpenSession();
        var transaction = await session.Begin(api);

        var free = await session.Get<ClassGroup, ClassGroupKey>(
            api,
            new ClassGroupKey(mine, id),
            LockMode.UpgradeNoWait
        );

        await Assert.That(free!.Name).IsEqualTo("mine");

        // The same local id under the other tenant is the row the rival holds.
        var refused = await Assert
            .That(async () =>
                await session.Get<ClassGroup, ClassGroupKey>(
                    api,
                    new ClassGroupKey(theirs, id),
                    LockMode.UpgradeNoWait
                )
            )
            .Throws<PostgresException>();

        await Assert.That(refused!.SqlState).IsEqualTo(LockNotAvailable);

        _ = transaction;
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task BothCollectionFormsLoadByTheWholeOwnerKeyWhenTwoTenantsShareALocalId(
        SessionApi api
    )
    {
        var id = Guid.CreateVersion7();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var (seatOne, seatTwo) = (Guid.NewGuid(), Guid.NewGuid());
        var (linkOne, linkTwo) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(first, id, "first");
        await SeedGroupAsync(second, id, "second");
        await ExecuteAsync(
            "INSERT INTO campus.seats VALUES ($1, $2, 'one', $3, NULL)",
            first,
            seatOne,
            id
        );
        await ExecuteAsync(
            "INSERT INTO campus.seats VALUES ($1, $2, 'two', $3, NULL)",
            second,
            seatTwo,
            id
        );
        await ExecuteAsync(
            "INSERT INTO campus.staff_links VALUES ($1, $2, 'tutor', $3)",
            first,
            linkOne,
            id
        );
        await ExecuteAsync(
            "INSERT INTO campus.staff_links VALUES ($1, $2, 'aide', $3)",
            second,
            linkTwo,
            id
        );

        await using var dataSource = new NpgsqlSlimDataSourceBuilder(database.ConnectionString)
            .EnableArrays()
            .Build();

        // A batched lazy load: both owners are tracked, so one statement serves both collections.
        await using (var session = Factory(dataSource).OpenSession())
        {
            var one = (
                await session.Get<ClassGroup, ClassGroupKey>(api, new ClassGroupKey(first, id))
            )!;
            var two = (
                await session.Get<ClassGroup, ClassGroupKey>(api, new ClassGroupKey(second, id))
            )!;

            await session.Initialize(api, one.Seats);
            await session.Initialize(api, one.Staff);

            await Assert
                .That(one.Seats.Select(seat => seat.Id.Id).SequenceEqual([seatOne]))
                .IsTrue();
            await Assert
                .That(two.Seats.Select(seat => seat.Id.Id).SequenceEqual([seatTwo]))
                .IsTrue();
            await Assert
                .That(one.Staff.Select(link => link.Role).SequenceEqual(["tutor"]))
                .IsTrue();
            await Assert.That(two.Staff.Select(link => link.Role).SequenceEqual(["aide"])).IsTrue();
        }

        // A fetched collection.
        await using (var session = Factory(dataSource).OpenSession())
        {
            var criteria = session
                .Query<ClassGroup>()
                .Where(
                    Restrictions.Or(
                        ClassGroupColumns.IdEq(new ClassGroupKey(first, id)),
                        ClassGroupColumns.IdEq(new ClassGroupKey(second, id))
                    )
                )
                .Fetch(ClassGroupAssociations.Seats);

            var listed = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

            await Assert.That(listed).Count().IsEqualTo(2);
            await Assert
                .That(listed.Single(group => group.Id.TenantId == first).Seats.Single().Id.Id)
                .IsEqualTo(seatOne);
            await Assert
                .That(listed.Single(group => group.Id.TenantId == second).Seats.Single().Id.Id)
                .IsEqualTo(seatTwo);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AKeyOwningMembershipChangeGuardsTheOwnerByItsXmin(SessionApi api)
    {
        var (tenant, id) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(tenant, id, "shared");

        await using var winner = Factory(database.DataSource).OpenSession();
        await using var loser = Factory(database.DataSource).OpenSession();
        var key = new ClassGroupKey(tenant, id);
        var first = (await winner.Get<ClassGroup, ClassGroupKey>(api, key))!;
        var second = (await loser.Get<ClassGroup, ClassGroupKey>(api, key))!;

        await winner.Initialize(api, first.Staff);
        await loser.Initialize(api, second.Staff);

        first.Staff.Add(new StaffLink(new StaffLinkKey(tenant, Guid.CreateVersion7()), "tutor"));
        await winner.Flush(api);

        second.Staff.Add(new StaffLink(new StaffLinkKey(tenant, Guid.CreateVersion7()), "aide"));

        await Assert.That(async () => await loser.Flush(api)).Throws<StaleObjectStateException>();
        await Assert
            .That(
                await ScalarAsync<long>(
                    "SELECT count(*) FROM campus.staff_links WHERE tenant_id = $1 AND class_group_id = $2",
                    tenant,
                    id
                )
            )
            .IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AWholeKeyCriterionFindsTheRowOfItsTenant(SessionApi api)
    {
        var id = Guid.CreateVersion7();
        var (mine, theirs) = (Guid.NewGuid(), Guid.NewGuid());

        await SeedGroupAsync(mine, id, "mine");
        await SeedGroupAsync(theirs, id, "theirs");

        await using var session = Factory(database.DataSource).OpenSession();
        var criteria = session
            .Query<ClassGroup>()
            .Where(ClassGroupColumns.IdEq(new ClassGroupKey(theirs, id)));
        var found = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

        await Assert.That(found.Single().Name).IsEqualTo("theirs");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReferenceThatOwnsBothColumnsWritesThemTogetherAndIsAbsentWhenBothAreNull(
        SessionApi api
    )
    {
        var (tenant, group) = (Guid.NewGuid(), Guid.NewGuid());
        var note = new Note(Guid.CreateVersion7(), "remember");

        await SeedGroupAsync(tenant, group, "Class A");

        await using var session = Factory(database.DataSource).OpenSession();
        var owner = (
            await session.Get<ClassGroup, ClassGroupKey>(api, new ClassGroupKey(tenant, group))
        )!;

        note.AttachTo(owner);
        session.Add(note);
        await session.Flush(api);

        await Assert
            .That(
                await ScalarAsync<Guid>(
                    "SELECT group_tenant_id FROM campus.notes WHERE id = $1",
                    note.Id
                )
            )
            .IsEqualTo(tenant);

        await using (var reader = Factory(database.DataSource).OpenSession())
        {
            var read = (await reader.Get<Note, Guid>(api, note.Id))!;

            await Assert.That(read.GroupId).IsEqualTo(new ClassGroupKey(tenant, group));

            read.Detach();
            await reader.Flush(api);
        }

        await Assert
            .That(
                await ScalarAsync<Guid?>(
                    "SELECT group_tenant_id FROM campus.notes WHERE id = $1",
                    note.Id
                )
            )
            .IsNull();
        await Assert
            .That(
                await ScalarAsync<Guid?>("SELECT group_id FROM campus.notes WHERE id = $1", note.Id)
            )
            .IsNull();

        // Half a key is data the mapping contradicts, never a reference with a default tenant.
        await ExecuteAsync(
            "UPDATE campus.notes SET group_tenant_id = $2 WHERE id = $1",
            note.Id,
            tenant
        );

        await using var broken = Factory(database.DataSource).OpenSession();

        await Assert
            .That(async () => await broken.Get<Note, Guid>(api, note.Id))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("are NULL and some are not");
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), static catalog =>
        {
            catalog.Add<ClassGroupPersistence, ClassGroup, ClassGroupKey, ClassGroupSnapshot>();
            catalog.Add<SubjectPersistence, Subject, SubjectKey, SubjectSnapshot>();
            catalog.Add<SeatPersistence, Seat, SeatKey, SeatSnapshot>();
            catalog.Add<StaffLinkPersistence, StaffLink, StaffLinkKey, StaffLinkSnapshot>();
            catalog.Add<NotePersistence, Note, Guid, NoteSnapshot>();
        });

    private Task SeedGroupAsync(Guid tenant, Guid id, string name) =>
        ExecuteAsync(
            "INSERT INTO campus.class_groups (tenant_id, id, name) VALUES ($1, $2, '" + name + "')",
            tenant,
            id
        );

    private async Task ExecuteAsync(string sql, params Guid[] values)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = value });
        }

        await command.ExecuteNonQueryAsync();
    }

    private async Task<T?> ScalarAsync<T>(string sql, params Guid[] values)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = value });
        }

        var scalar = await command.ExecuteScalarAsync();

        return scalar is null or DBNull ? default : (T)scalar;
    }

    private Task<long> GroupsOfAsync(Guid id) =>
        ScalarAsync<long>("SELECT count(*) FROM campus.class_groups WHERE id = $1", id);
}
