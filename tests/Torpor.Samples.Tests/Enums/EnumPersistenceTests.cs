using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sql.Dialects;
using Torpor.Sql.Enums;
using Torpor.Testing.Appointments;
using Torpor.Testing.Sessions;
using Torpor.Testing.Visits;

namespace Torpor.Samples.Tests.Enums;

/// <summary>
/// An entity with one column of every enum storage, on the fake database (ADR-0021): what each
/// storage binds on insert, update and in a criterion, what it reads, and the error for a value the
/// enum does not declare.
/// </summary>
public sealed class EnumPersistenceTests
{
    private static readonly string[] Columns =
    [
        "id",
        "status",
        "previous",
        "kind",
        "access",
        "mood",
        "backup",
    ];

    private static readonly Guid Id = Guid.Parse("00000000-0000-4000-8000-000000000001");

    private const string Select =
        "SELECT \"id\", \"status\", \"previous\", \"kind\", \"access\", \"mood\", \"backup\" FROM \"enum_scenarios\".\"appointments\"";

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task InsertBindsEachStorageAsItsProviderType(SessionApi api)
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();

        session.Add(
            new Appointment(
                Id,
                AppointmentStatus.NoShow,
                AppointmentKind.Call,
                Access.Read | Access.Write,
                Mood.Sad
            )
        );

        await session.Flush(api);

        await Assert
            .That(scenario.Database.Commands[0].ParameterText)
            .IsEqualTo(
                $"Guid:{Id} | String:no_show | String:NULL | Int16:2 | Int32:3 | String:Sad@enum_scenarios.mood | String:NULL@enum_scenarios.mood"
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UpdateBindsTheChangedEnumColumnsAndANullableNull(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(Row("draft", null, (short)1, 0, "Happy", null));

        await using var session = scenario.Factory.OpenSession();
        var appointment = await session.Get<Appointment, Guid>(api, Id);

        appointment!.MoveTo(AppointmentStatus.Placed);
        appointment.BackUpWith(Mood.Sad);
        await session.Flush(api);

        var update = scenario.Database.Commands[1];

        await Assert.That(update.Sql).StartsWith("UPDATE \"enum_scenarios\".\"appointments\"");
        await Assert.That(update.ParameterText).Contains("String:placed");
        await Assert.That(update.ParameterText).Contains("String:draft");
        await Assert.That(update.ParameterText).Contains("String:Sad@enum_scenarios.mood");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task HydrationReadsEachStorage(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(Row("placed", "draft", (short)2, 6, "Sad", "Happy"));

        await using var session = scenario.Factory.OpenSession();
        var appointment = await session.Get<Appointment, Guid>(api, Id);

        await Assert.That(appointment!.Status).IsEqualTo(AppointmentStatus.Placed);
        await Assert.That(appointment.Previous).IsEqualTo(AppointmentStatus.Draft);
        await Assert.That(appointment.Kind).IsEqualTo(AppointmentKind.Call);
        await Assert.That(appointment.Access).IsEqualTo(Access.Write | Access.Admin);
        await Assert.That(appointment.Mood).IsEqualTo(Mood.Sad);
        await Assert.That(appointment.Backup).IsEqualTo(Mood.Happy);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullableEnumReadsNullFromNull(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(Row("draft", null, (short)1, 0, "Happy", null));

        await using var session = scenario.Factory.OpenSession();
        var appointment = await session.Get<Appointment, Guid>(api, Id);

        await Assert.That(appointment!.Previous).IsNull();
        await Assert.That(appointment.Backup).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnknownTextThrowsNamingTheColumnAndTheValue(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(Row("nope", null, (short)1, 0, "Happy", null));

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () => await session.Get<Appointment, Guid>(api, Id))
            .Throws<InvalidOperationException>()
            .WithMessage(
                "Column status of enum_scenarios.appointments holds 'nope', which is not a member of Torpor.Testing.Appointments.AppointmentStatus"
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUndeclaredIntegerThrowsNamingTheColumnAndTheValue(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(Row("draft", null, (short)7, 0, "Happy", null));

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () => await session.Get<Appointment, Guid>(api, Id))
            .Throws<InvalidOperationException>()
            .WithMessage(
                "Column kind of enum_scenarios.appointments holds 7, which is not a value of Torpor.Testing.Appointments.AppointmentKind"
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UndeclaredFlagBitsThrowNamingTheColumnAndTheValue(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(Row("draft", null, (short)1, 12, "Happy", null));

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () => await session.Get<Appointment, Guid>(api, Id))
            .Throws<InvalidOperationException>()
            .WithMessage(
                "Column access of enum_scenarios.appointments holds 12, which has bits Torpor.Testing.Appointments.Access does not declare"
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANativeLabelTheEnumLacksThrowsNamingTheColumnAndTheValue(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow(Row("draft", null, (short)1, 0, "Angry", null));

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () => await session.Get<Appointment, Guid>(api, Id))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Column mood of enum_scenarios.appointments holds 'Angry'");
    }

    [Test]
    public async Task CriteriaBindEachStorageThroughItsColumn()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow(Columns);
        scenario.Database.ReturnsNoRow(Columns);
        scenario.Database.ReturnsNoRow(Columns);
        scenario.Database.ReturnsNoRow(Columns);

        session
            .Query<Appointment>()
            .Where(AppointmentColumns.Status.Eq(AppointmentStatus.Placed))
            .List();

        session.Query<Appointment>().Where(AppointmentColumns.Kind.Eq(AppointmentKind.Call)).List();

        session
            .Query<Appointment>()
            .Where(AppointmentColumns.Access.Eq(Access.Read | Access.Write))
            .List();

        session.Query<Appointment>().Where(AppointmentColumns.Mood.Eq(Mood.Sad)).List();

        await Assert
            .That(
                string.Join(
                    " / ",
                    scenario.Database.Commands.Select(command => command.ParameterText)
                )
            )
            .IsEqualTo("String:placed / Int16:2 / Int32:3 / String:Sad@enum_scenarios.mood");

        await Assert
            .That(scenario.Database.Commands[0].Sql)
            .IsEqualTo(Select + " WHERE \"status\" = $1");
    }

    [Test]
    public async Task InBindsOneParameterPerValue()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow(Columns);

        session
            .Query<Appointment>()
            .Where(AppointmentColumns.Status.In(AppointmentStatus.Draft, AppointmentStatus.NoShow))
            .List();

        await Assert
            .That(scenario.Database.Commands[0].ParameterText)
            .IsEqualTo("String:draft | String:no_show");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADtoProjectionReadsEveryEnumThroughItsRegisteredStorage(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([
            ("status", "no_show"),
            ("previous", null),
            ("kind", (short)2),
            ("access", 5),
            ("mood", "Sad"),
            ("backup", "Happy"),
        ]);

        await using var session = scenario.Factory.OpenSession();

        var summary = await session
            .CreateSQLQuery(
                $"SELECT status, previous, kind, access, mood, backup FROM enum_scenarios.appointments"
            )
            .SetResultTransformer(Transformers.AliasToBean<AppointmentSummary>())
            .UniqueResult(api);

        await Assert.That(summary!.Status).IsEqualTo(AppointmentStatus.NoShow);
        await Assert.That(summary.Previous).IsNull();
        await Assert.That(summary.Kind).IsEqualTo(AppointmentKind.Call);
        await Assert.That(summary.Access).IsEqualTo(Access.Read | Access.Admin);
        await Assert.That(summary.Mood).IsEqualTo(Mood.Sad);
        await Assert.That(summary.Backup).IsEqualTo(Mood.Happy);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANativeSqlHoleBindsAnEnumThroughItsRegisteredStorage(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsNoRow(Columns);

        await using var session = scenario.Factory.OpenSession();

        await session
            .CreateSQLQuery(
                $"SELECT * FROM enum_scenarios.appointments WHERE mood = {Mood.Sad} AND status = {AppointmentStatus.Draft}"
            )
            .AddEntity<Appointment>()
            .List(api);

        await Assert
            .That(scenario.Database.Commands[0].ParameterText)
            .IsEqualTo("String:Sad@enum_scenarios.mood | String:draft");
    }

    [Test]
    public async Task EveryEnumColumnIsRegisteredForTheMigrationsDdl()
    {
        // The generated registry needs no factory: it is only read.
        var catalog = new MappingCatalog();

        AppointmentMappings.AddTo(catalog);

        var statements = EnumDdlScript
            .For(catalog.EnumColumns, PostgreSqlDialect.Instance)
            .Select(statement => statement.Sql)
            .ToList();

        await Assert
            .That(statements)
            .Contains(
                "ALTER TABLE \"enum_scenarios\".\"appointments\" ADD CONSTRAINT \"appointments_status_enum_check\" CHECK (\"status\" IN ('draft', 'placed', 'no_show'))"
            );

        await Assert
            .That(statements)
            .Contains(
                "ALTER TABLE \"enum_scenarios\".\"appointments\" ADD CONSTRAINT \"appointments_kind_enum_check\" CHECK (\"kind\" IN (1, 2))"
            );

        await Assert
            .That(statements)
            .Contains(
                "ALTER TABLE \"enum_scenarios\".\"appointments\" ADD CONSTRAINT \"appointments_access_enum_check\" CHECK ((\"access\" & ~7) = 0)"
            );

        await Assert
            .That(statements)
            .Contains("CREATE TYPE \"enum_scenarios\".\"mood\" AS ENUM ('Happy', 'Sad')");

        await Assert.That(statements.First()).StartsWith("CREATE TYPE");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUndeclaredValueIsRefusedOnTheWriteInEveryStorage(SessionApi api)
    {
        await AssertWriteRefused(
            api,
            (AppointmentStatus)9,
            AppointmentKind.Call,
            Access.Read,
            Mood.Sad,
            "9 is not a declared member of Torpor.Testing.Appointments.AppointmentStatus"
        );

        await AssertWriteRefused(
            api,
            AppointmentStatus.Draft,
            (AppointmentKind)9,
            Access.Read,
            Mood.Sad,
            "9 is not a value of Torpor.Testing.Appointments.AppointmentKind"
        );

        await AssertWriteRefused(
            api,
            AppointmentStatus.Draft,
            AppointmentKind.Call,
            (Access)8,
            Mood.Sad,
            "8 has bits Torpor.Testing.Appointments.Access does not declare"
        );

        await AssertWriteRefused(
            api,
            AppointmentStatus.Draft,
            AppointmentKind.Call,
            Access.Read,
            (Mood)9,
            "9 is not a declared member of Torpor.Testing.Appointments.Mood"
        );
    }

    [Test]
    public async Task AnUndeclaredValueIsRefusedWhenACriterionBindsIt()
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(() =>
                session
                    .Query<Appointment>()
                    .Where(AppointmentColumns.Kind.Eq((AppointmentKind)9))
                    .List()
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining(
                "9 is not a value of Torpor.Testing.Appointments.AppointmentKind"
            );

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    private static async Task AssertWriteRefused(
        SessionApi api,
        AppointmentStatus status,
        AppointmentKind kind,
        Access access,
        Mood mood,
        string message
    )
    {
        var scenario = Scenario();

        await using var session = scenario.Factory.OpenSession();

        session.Add(new Appointment(Id, status, kind, access, mood));

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(message);

        await Assert.That(scenario.Database.Persisted).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TwoAssembliesThatStoreAnEnumTheSameWayMakeOneClaimAndProject(SessionApi api)
    {
        var scenario = new SessionScenario(register: catalog =>
        {
            AppointmentMappings.AddTo(catalog);
            VisitMappings.AddTo(catalog);
        });

        scenario.Database.ReturnsRow([
            ("status", "no_show"),
            ("previous", null),
            ("kind", (short)2),
            ("access", 5),
            ("mood", "Sad"),
            ("backup", "Happy"),
        ]);

        await using var session = scenario.Factory.OpenSession();

        var summary = await session
            .CreateSQLQuery(
                $"SELECT status, previous, kind, access, mood, backup FROM enum_scenarios.appointments"
            )
            .SetResultTransformer(Transformers.AliasToBean<AppointmentSummary>())
            .UniqueResult(api);

        await Assert.That(summary!.Status).IsEqualTo(AppointmentStatus.NoShow);

        scenario.Database.ReturnsNoRow(["id", "status"]);

        await session
            .CreateSQLQuery($"SELECT * FROM visits WHERE status = {AppointmentStatus.Placed}")
            .AddEntity<Visit>()
            .List(api);

        await Assert.That(scenario.Database.Commands[1].ParameterText).IsEqualTo("String:placed");
    }

    private static SessionScenario Scenario() =>
        new(register: catalog =>
        {
            SessionScenario.RegisterOrdersAndLabels(catalog);
            AppointmentMappings.AddTo(catalog);
        });

    private static (string Name, object? Value)[] Row(
        string status,
        string? previous,
        short kind,
        int access,
        string mood,
        string? backup
    ) =>
        [
            ("id", Id),
            ("status", status),
            ("previous", previous),
            ("kind", kind),
            ("access", access),
            ("mood", mood),
            ("backup", backup),
        ];
}
