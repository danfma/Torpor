using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.CompositeKeys;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Testing.Publishing.Classes;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.CompositeKeys;

/// <summary>
/// References and collections of composite keys over the fake database (ADR-0026, Decisions 3 to 5):
/// the generated persistences read and write every column of the key, share the tenant column the
/// seat's own key already writes, and load by the whole key.
/// </summary>
public sealed class CompositeAssociationSessionTests
{
    private const string SelectSeat =
        "SELECT \"tenant_id\", \"id\", \"label\", \"class_group_id\", \"subject_code\" FROM \"campus\".\"seats\" WHERE \"tenant_id\" = $1 AND \"id\" = $2";

    private const string SelectGroup =
        "SELECT \"tenant_id\", \"id\", \"name\", \"xmin\" FROM \"campus\".\"class_groups\" WHERE \"tenant_id\" = $1 AND \"id\" = $2";

    private const string SelectSeatsOfGroup =
        "SELECT \"tenant_id\", \"id\", \"label\", \"class_group_id\", \"subject_code\" FROM \"campus\".\"seats\" WHERE \"tenant_id\" = $1 AND \"class_group_id\" = $2";

    private const string SelectStaffOfGroup =
        "SELECT \"tenant_id\", \"id\", \"role\" FROM \"campus\".\"staff_links\" WHERE \"tenant_id\" = $1 AND \"class_group_id\" = $2";

    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid GroupId = Guid.Parse("a0000000-0000-0000-0000-00000000000a");
    private static readonly Guid SeatId = Guid.Parse("b0000000-0000-0000-0000-00000000000b");
    private static readonly Guid LinkId = Guid.Parse("c0000000-0000-0000-0000-00000000000c");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASeatReadsItsReferencesFromTheSharedAndTheOwnColumns(SessionApi api)
    {
        var scenario = Scenario();
        var seatKey = new SeatKey(Tenant, SeatId);

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(SeatRow(SeatId, "A1", "MAT"));

        var seat = await session.Get<Seat, SeatKey>(api, seatKey);

        await Assert.That(seat!.ClassGroupId).IsEqualTo(new ClassGroupKey(Tenant, GroupId));
        await Assert.That(seat.SubjectId).IsEqualTo(new SubjectKey(Tenant, "MAT"));
        await Assert.That(scenario.Database.Commands[0].Sql).IsEqualTo(SelectSeat);
    }

    [Test]
    public async Task ACriterionOnAnOwnLeafOfACompositeReferenceComparesItsColumn()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(SeatRow(SeatId, "A1", "MAT"));

        var seats = session
            .Query<Seat>()
            .Where(SeatColumns.ClassGroupId.Eq(GroupId))
            .Where(SeatColumns.SubjectCode.Eq("MAT"))
            .List();

        await Assert.That(seats).HasSingleItem();
        await Assert
            .That(scenario.Database.Commands[0].Sql)
            .EndsWith("WHERE \"class_group_id\" = $1 AND \"subject_code\" = $2");
        await Assert
            .That(scenario.Database.Commands[0].ParameterText)
            .IsEqualTo($"Guid:{GroupId} | String:MAT");
    }

    [Test]
    public async Task ANullOwnColumnMakesTheNullableCompositeReferenceAbsent()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(SeatRow(SeatId, "A1", null));

        var seat = session.Get<Seat, SeatKey>(new SeatKey(Tenant, SeatId));

        await Assert.That(seat!.SubjectId).IsNull();
        await Assert.That(seat.ClassGroupId).IsEqualTo(new ClassGroupKey(Tenant, GroupId));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFullReferenceToACompositeKeyInitializesOneAndSeveralTargets(SessionApi api)
    {
        var otherGroupId = Guid.Parse("a0000000-0000-0000-0000-00000000000f");
        var firstDeskId = Guid.Parse("d0000000-0000-0000-0000-000000000001");
        var secondDeskId = Guid.Parse("d0000000-0000-0000-0000-000000000002");
        var thirdDeskId = Guid.Parse("d0000000-0000-0000-0000-000000000003");
        var scenario = DeskScenario();

        // One distinct missing key uses SelectById.
        scenario.Database.ReturnsRow(DeskRow(firstDeskId, Tenant, GroupId));
        scenario.Database.ReturnsRow(GroupRow("Class A"));

        await using (var session = scenario.Factory.OpenSession())
        {
            var desk = (await session.Get<Desk, Guid>(api, firstDeskId))!;

            await Assert.That(desk.Group.IsLoaded).IsFalse();
            await session.Initialize(api, desk, DeskAssociations.Group);
            await Assert.That(desk.Group.IsLoaded).IsTrue();
            await Assert.That(desk.Group.Target.Name).IsEqualTo("Class A");
            await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
            await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectGroup);

            // Already tracked: zero statements.
            await session.Initialize(api, desk, DeskAssociations.Group);
            await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        }

        // Two distinct missing keys (across three owners) deduplicate and use unnest SelectByKeys.
        var multi = DeskScenario();

        multi.Database.ReturnsRows(
            DeskRow(firstDeskId, Tenant, GroupId),
            [
                [secondDeskId, Tenant, GroupId],
                [thirdDeskId, Tenant, otherGroupId],
            ]
        );

        multi.Database.ReturnsRows(
            GroupRow("Class A"),
            [
                [Tenant, otherGroupId, "Class B", 2u],
            ]
        );

        await using (var session = multi.Factory.OpenSession())
        {
            var query = session.Query<Desk>();
            var desks = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await session.Initialize(api, desks, DeskAssociations.Group);

            await Assert.That(multi.Database.Commands).Count().IsEqualTo(2);

            await Assert
                .That(multi.Database.Commands[1].Sql)
                .IsEqualTo(
                    "SELECT \"tenant_id\", \"id\", \"name\", \"xmin\" FROM \"campus\".\"class_groups\" WHERE (\"tenant_id\", \"id\") IN (SELECT * FROM unnest($1, $2))"
                );

            await Assert
                .That(multi.Database.Commands[1].ParameterText)
                .IsEqualTo($"Guid[]:{Tenant},{Tenant} | Guid[]:{GroupId},{otherGroupId}");

            await Assert.That(desks[0].Group.Target.Name).IsEqualTo("Class A");

            await Assert
                .That(ReferenceEquals(desks[0].Group.Target, desks[1].Group.Target))
                .IsTrue();

            await Assert.That(desks[2].Group.Target.Name).IsEqualTo("Class B");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFullReferenceToACompositeKeyFetchesWithCriteriaAndGet(SessionApi api)
    {
        var firstDeskId = Guid.Parse("d0000000-0000-0000-0000-000000000001");
        var criteriaScenario = DeskScenario();

        criteriaScenario.Database.ReturnsRow(DeskRow(firstDeskId, Tenant, GroupId));
        criteriaScenario.Database.ReturnsRow(GroupRow("Class A"));

        await using (var session = criteriaScenario.Factory.OpenSession())
        {
            var query = session.Query<Desk>().Fetch(DeskAssociations.Group);
            var desks = api == SessionApi.Async ? await query.ListAsync() : query.List();

            await Assert.That(criteriaScenario.Database.Commands).Count().IsEqualTo(2);
            await Assert.That(criteriaScenario.Database.Commands[1].Sql).IsEqualTo(SelectGroup);
            await Assert.That(desks.Single().Group.Target.Name).IsEqualTo("Class A");
        }

        var getScenario = DeskScenario();

        getScenario.Database.ReturnsRow(DeskRow(firstDeskId, Tenant, GroupId));
        getScenario.Database.ReturnsRow(GroupRow("Class A"));

        await using (var session = getScenario.Factory.OpenSession())
        {
            var desk = (await session.Get(api, firstDeskId, DeskAssociations.Group))!;

            await Assert.That(getScenario.Database.Commands).Count().IsEqualTo(2);
            await Assert.That(getScenario.Database.Commands[1].Sql).IsEqualTo(SelectGroup);
            await Assert.That(desk.Group.Target.Name).IsEqualTo("Class A");
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMissingCompositeTargetThrowsWithoutWritingFieldsOrStagingRows(SessionApi api)
    {
        var otherGroupId = Guid.Parse("a0000000-0000-0000-0000-00000000000f");
        var firstDeskId = Guid.Parse("d0000000-0000-0000-0000-000000000001");
        var secondDeskId = Guid.Parse("d0000000-0000-0000-0000-000000000002");
        var scenario = DeskScenario();

        scenario.Database.ReturnsRows(
            DeskRow(firstDeskId, Tenant, GroupId),
            [
                [secondDeskId, Tenant, otherGroupId],
            ]
        );

        scenario.Database.ReturnsRow(GroupRow("Class A"));

        await using var session = scenario.Factory.OpenSession();
        var query = session.Query<Desk>();
        var desks = api == SessionApi.Async ? await query.ListAsync() : query.List();

        await Assert
            .That(async () => await session.Initialize(api, desks, DeskAssociations.Group))
            .Throws<ObjectNotFoundException>();

        await Assert.That(desks[0].Group.IsLoaded).IsFalse();
        await Assert.That(desks[1].Group.IsLoaded).IsFalse();

        // Confirm staging was dropped: initializing desk 0 must send a SELECT instead of hitting the identity map.
        scenario.Database.ReturnsRow(GroupRow("Class A"));
        await session.Initialize(api, desks[0], DeskAssociations.Group);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(3);
        await Assert.That(desks[0].Group.Target.Name).IsEqualTo("Class A");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushWritesTheSharedTenantColumnOnceAndTheOwnReferenceColumns(SessionApi api)
    {
        var scenario = Scenario();
        var group = new ClassGroup(new ClassGroupKey(Tenant, GroupId), "Class A");
        var subject = new Subject(new SubjectKey(Tenant, "MAT"), "Maths");
        var seat = new Seat(new SeatKey(Tenant, SeatId), "A1");

        seat.SeatIn(group);
        seat.Study(subject);
        group.Seats.Add(seat);

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsVersions(1u);
        session.Add(subject);
        session.Add(group);

        await session.Flush(api);

        var seatInsert = scenario.Database.Commands.Single(command =>
            command.Sql.Contains("\"seats\"", StringComparison.Ordinal)
        );

        await Assert
            .That(seatInsert.Sql)
            .IsEqualTo(
                "INSERT INTO \"campus\".\"seats\" (\"tenant_id\", \"id\", \"label\", \"class_group_id\", \"subject_code\") VALUES ($1, $2, $3, $4, $5)"
            );
        await Assert
            .That(seatInsert.ParameterText)
            .IsEqualTo($"Guid:{Tenant} | Guid:{SeatId} | String:A1 | Guid:{GroupId} | String:MAT");
    }

    [Test]
    public async Task ChangingOneOwnReferenceColumnUpdatesOnlyIt()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(SeatRow(SeatId, "A1", "MAT"));
        scenario.Database.ReturnsRow(SubjectRow("CHE"));

        var seat = session.Get<Seat, SeatKey>(new SeatKey(Tenant, SeatId))!;
        var subject = session.Get<Subject, SubjectKey>(new SubjectKey(Tenant, "CHE"))!;

        seat.Study(subject);
        session.Flush();

        var update = scenario.Database.Commands[^1];

        await Assert
            .That(update.Sql)
            .IsEqualTo(
                "UPDATE \"campus\".\"seats\" SET \"subject_code\" = $1 WHERE \"tenant_id\" = $2 AND \"id\" = $3"
            );
        await Assert
            .That(update.ParameterText)
            .IsEqualTo($"String:CHE | Guid:{Tenant} | Guid:{SeatId}");
    }

    [Test]
    public async Task AnInverseCollectionLoadsByTheWholeOwnerKeyAndAKeyOwningOneToo()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(GroupRow("Class A"));
        scenario.Database.ReturnsRow(SeatRow(SeatId, "A1", "MAT"));
        scenario.Database.ReturnsRow([("tenant_id", Tenant), ("id", LinkId), ("role", "tutor")]);

        var group = session.Get<ClassGroup, ClassGroupKey>(new ClassGroupKey(Tenant, GroupId))!;

        await Assert.That(group.Seats).Count().IsEqualTo(1);
        await Assert.That(group.Staff).Count().IsEqualTo(1);
        await Assert.That(scenario.Database.Commands[1].Sql).IsEqualTo(SelectSeatsOfGroup);
        await Assert.That(scenario.Database.Commands[2].Sql).IsEqualTo(SelectStaffOfGroup);

        foreach (var command in scenario.Database.Commands.Skip(1))
        {
            await Assert.That(command.ParameterText).IsEqualTo($"Guid:{Tenant} | Guid:{GroupId}");
        }
    }

    [Test]
    public async Task AKeyOwningChildInsertsOnlyTheOwnerKeyColumnsItDoesNotMapItself()
    {
        var scenario = Scenario();
        var group = new ClassGroup(new ClassGroupKey(Tenant, GroupId), "Class A");

        group.Staff.Add(new StaffLink(new StaffLinkKey(Tenant, LinkId), "tutor"));

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsVersions(1u);
        session.Add(group);
        session.Flush();

        var insert = scenario.Database.Commands.Single(command =>
            command.Sql.Contains("\"staff_links\"", StringComparison.Ordinal)
        );

        await Assert
            .That(insert.Sql)
            .IsEqualTo(
                "INSERT INTO \"campus\".\"staff_links\" (\"tenant_id\", \"id\", \"role\", \"class_group_id\") VALUES ($1, $2, $3, $4)"
            );
        await Assert
            .That(insert.ParameterText)
            .IsEqualTo($"Guid:{Tenant} | Guid:{LinkId} | String:tutor | Guid:{GroupId}");
    }

    [Test]
    public async Task OneBatchLoadsTheCollectionsOfSeveralOwnersThroughOneArrayPerKeyColumn()
    {
        var scenario = Scenario();
        var other = Guid.Parse("a0000000-0000-0000-0000-0000000000a2");

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(GroupRow("Class A"));
        scenario.Database.ReturnsRow([
            ("tenant_id", Tenant),
            ("id", other),
            ("name", "Class B"),
            ("xmin", 3u),
        ]);
        scenario.Database.ReturnsRow(SeatRow(SeatId, "A1", "MAT"));

        var first = session.Get<ClassGroup, ClassGroupKey>(new ClassGroupKey(Tenant, GroupId))!;
        var second = session.Get<ClassGroup, ClassGroupKey>(new ClassGroupKey(Tenant, other))!;

        await Assert.That(first.Seats).Count().IsEqualTo(1);
        await Assert.That(second.Seats).IsEmpty();

        var batch = scenario.Database.Commands[2];

        await Assert
            .That(batch.Sql)
            .IsEqualTo(
                "SELECT \"tenant_id\", \"id\", \"label\", \"class_group_id\", \"subject_code\" FROM \"campus\".\"seats\" WHERE (\"tenant_id\", \"class_group_id\") IN (SELECT * FROM unnest($1, $2))"
            );
        await Assert
            .That(batch.ParameterText)
            .IsEqualTo($"Guid[]:{Tenant},{Tenant} | Guid[]:{GroupId},{other}");
    }

    [Test]
    public async Task DetachingACompositeReferenceThatOwnsEveryColumnWritesNullInAllOfThem()
    {
        var scenario = Scenario();
        var noteId = Guid.Parse("d0000000-0000-0000-0000-00000000000d");

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([
            ("id", noteId),
            ("text", "n"),
            ("group_tenant_id", Tenant),
            ("group_id", GroupId),
        ]);

        var note = session.Get<Note, Guid>(noteId)!;

        await Assert.That(note.GroupId).IsEqualTo(new ClassGroupKey(Tenant, GroupId));

        note.Detach();
        session.Flush();

        var update = scenario.Database.Commands[^1];

        await Assert
            .That(update.Sql)
            .IsEqualTo(
                "UPDATE \"campus\".\"notes\" SET \"group_tenant_id\" = $1, \"group_id\" = $2 WHERE \"id\" = $3"
            );
        await Assert.That(update.ParameterText).IsEqualTo($"Guid:NULL | Guid:NULL | Guid:{noteId}");
    }

    private static SessionScenario Scenario() =>
        new(catalog =>
        {
            catalog.Add<ClassGroupPersistence, ClassGroup, ClassGroupKey, ClassGroupSnapshot>();
            catalog.Add<SubjectPersistence, Subject, SubjectKey, SubjectSnapshot>();
            catalog.Add<SeatPersistence, Seat, SeatKey, SeatSnapshot>();
            catalog.Add<StaffLinkPersistence, StaffLink, StaffLinkKey, StaffLinkSnapshot>();
            catalog.Add<NotePersistence, Note, Guid, NoteSnapshot>();
        });

    private static SessionScenario DeskScenario() =>
        new(catalog =>
        {
            catalog.Add<ClassGroupPersistence, ClassGroup, ClassGroupKey, ClassGroupSnapshot>();
            catalog.Add<SubjectPersistence, Subject, SubjectKey, SubjectSnapshot>();
            catalog.Add<SeatPersistence, Seat, SeatKey, SeatSnapshot>();
            catalog.Add<StaffLinkPersistence, StaffLink, StaffLinkKey, StaffLinkSnapshot>();
            catalog.Add<DeskPersistence, Desk, Guid, DeskSnapshot>();
        });

    private static (string Name, object? Value)[] DeskRow(Guid id, Guid tenant, Guid groupId) =>
        [("id", id), ("group_tenant_id", tenant), ("group_id", groupId)];

    private static (string Name, object? Value)[] SeatRow(Guid id, string label, string? subject) =>
        [
            ("tenant_id", Tenant),
            ("id", id),
            ("label", label),
            ("class_group_id", GroupId),
            ("subject_code", subject),
        ];

    private static (string Name, object? Value)[] GroupRow(string name) =>
        [("tenant_id", Tenant), ("id", GroupId), ("name", name), ("xmin", 1u)];

    private static (string Name, object? Value)[] SubjectRow(string code) =>
        [("tenant_id", Tenant), ("code", code), ("title", "Subject " + code)];
}
