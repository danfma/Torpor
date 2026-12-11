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
/// A column a composite key shares with another member (ADR-0026, Decisions 3 and 4) is written once,
/// by that member, so the key's leaf in it must hold the same value: otherwise the row would point at
/// the row of the same local key in another tenant. The flush refuses the mismatch before it writes.
/// </summary>
public sealed class SharedKeyColumnTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Other = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid GroupId = Guid.Parse("a0000000-0000-0000-0000-00000000000a");
    private static readonly Guid SeatId = Guid.Parse("b0000000-0000-0000-0000-00000000000b");
    private static readonly Guid LinkId = Guid.Parse("c0000000-0000-0000-0000-00000000000c");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASeatThatReferencesAnotherTenantsSubjectIsRefusedBeforeTheInsert(
        SessionApi api
    )
    {
        var scenario = Scenario();
        var seat = new Seat(new SeatKey(Tenant, SeatId), "A1");

        seat.SeatIn(new ClassGroupKey(Tenant, GroupId));
        seat.Study(new SubjectKey(Other, "MAT"));

        await using var session = scenario.Factory.OpenSession();

        session.Add(seat);

        await Assert
            .That(async () => await session.Flush(api))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("_subject")
            .And.WithMessageContaining("tenant_id");
        await Assert.That(Writes(scenario)).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASeatMovedToAnotherTenantsSubjectIsRefusedBeforeTheUpdate(SessionApi api)
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([
            ("tenant_id", Tenant),
            ("id", SeatId),
            ("label", "A1"),
            ("class_group_id", GroupId),
            ("subject_code", "MAT"),
        ]);

        var seat = (await session.Get<Seat, SeatKey>(api, new SeatKey(Tenant, SeatId)))!;

        seat.Study(new SubjectKey(Other, "CHE"));

        await Assert
            .That(async () => await session.Flush(api))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("_subject")
            .And.WithMessageContaining("tenant_id");
        await Assert.That(Writes(scenario)).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AKeyOwningChildOfAnotherTenantIsRefusedBeforeTheInsert(SessionApi api)
    {
        var scenario = Scenario();
        var group = new ClassGroup(new ClassGroupKey(Tenant, GroupId), "Class A");

        group.Staff.Add(new StaffLink(new StaffLinkKey(Other, LinkId), "tutor"));

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsVersions(1u);
        session.Add(group);

        await Assert
            .That(async () => await session.Flush(api))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("_staff")
            .And.WithMessageContaining("tenant_id");
        await Assert
            .That(
                Writes(scenario).Where(sql => sql.Contains("staff_links", StringComparison.Ordinal))
            )
            .IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AKeyOwningChildOfTheOwnersTenantIsInserted(SessionApi api)
    {
        var scenario = Scenario();
        var group = new ClassGroup(new ClassGroupKey(Tenant, GroupId), "Class A");

        group.Staff.Add(new StaffLink(new StaffLinkKey(Tenant, LinkId), "tutor"));

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsVersions(1u);
        session.Add(group);
        await session.Flush(api);

        var insert = scenario.Database.Commands.Single(command =>
            command.Sql.Contains("\"staff_links\"", StringComparison.Ordinal)
        );

        await Assert
            .That(insert.ParameterText)
            .IsEqualTo($"Guid:{Tenant} | Guid:{LinkId} | String:tutor | Guid:{GroupId}");
    }

    private static string[] Writes(SessionScenario scenario) =>
        [
            .. scenario
                .Database.Commands.Select(command => command.Sql)
                .Where(sql => !sql.StartsWith("SELECT", StringComparison.Ordinal)),
        ];

    private static SessionScenario Scenario() =>
        new(catalog =>
        {
            catalog.Add<ClassGroupPersistence, ClassGroup, ClassGroupKey, ClassGroupSnapshot>();
            catalog.Add<SubjectPersistence, Subject, SubjectKey, SubjectSnapshot>();
            catalog.Add<SeatPersistence, Seat, SeatKey, SeatSnapshot>();
            catalog.Add<StaffLinkPersistence, StaffLink, StaffLinkKey, StaffLinkSnapshot>();
        });
}
