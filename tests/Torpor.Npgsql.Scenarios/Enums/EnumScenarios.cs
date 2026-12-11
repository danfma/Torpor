using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql.Providers;
using Torpor.Testing.Appointments;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Enums;

/// <summary>
/// Enum columns of every storage against a real PostgreSQL (ADR-0021): text by name (snake_case),
/// a byte-backed enum as <c>smallint</c>, a <c>[Flags]</c> enum as <c>integer</c> and a native enum
/// type, in a schema-qualified table. The scenarios round-trip each, filter by each and project
/// them, read values the enum does not declare, and apply the DDL the mappings expose, proving that
/// an out-of-range value inserted by plain SQL is refused (<c>23514</c>, <c>22P02</c> for a native
/// label) and a valid one is accepted. A suite inherits them with <c>[InheritsTests]</c> and
/// supplies the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class EnumScenarios(ScenarioDatabase database)
{
    private const string CheckViolation = "23514";
    private const string InvalidTextRepresentation = "22P02";

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EachStorageIsWrittenAsItsColumnTypeAndReadBack(SessionApi api)
    {
        await using var scenario = await OpenAsync();
        var id = Guid.NewGuid();

        await using (var writer = scenario.OpenSession())
        {
            writer.Add(
                new Appointment(
                    id,
                    AppointmentStatus.NoShow,
                    AppointmentKind.Call,
                    Access.Read | Access.Admin,
                    Mood.Sad
                )
            );

            await writer.Flush(api);
        }

        await Assert.That(await RowAsync(id)).IsEqualTo("no_show|NULL|2|5|Sad|NULL");

        await using var reader = scenario.OpenSession();
        var loaded = (await reader.Get<Appointment, Guid>(api, id))!;

        await Assert.That(loaded.Status).IsEqualTo(AppointmentStatus.NoShow);
        await Assert.That(loaded.Previous).IsNull();
        await Assert.That(loaded.Kind).IsEqualTo(AppointmentKind.Call);
        await Assert.That(loaded.Access).IsEqualTo(Access.Read | Access.Admin);
        await Assert.That(loaded.Mood).IsEqualTo(Mood.Sad);
        await Assert.That(loaded.Backup).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateWritesTheChangedStoragesAndTheNullableOnesRoundTrip(SessionApi api)
    {
        await using var scenario = await OpenAsync();
        var id = await SeedAsync(scenario, api, AppointmentStatus.Draft, Access.None);

        await using (var session = scenario.OpenSession())
        {
            var appointment = (await session.Get<Appointment, Guid>(api, id))!;

            appointment.MoveTo(AppointmentStatus.Placed);
            appointment.BackUpWith(Mood.Happy);
            await session.Flush(api);
        }

        await Assert.That(await RowAsync(id)).IsEqualTo("placed|draft|1|0|Happy|Happy");

        await using (var session = scenario.OpenSession())
        {
            var appointment = (await session.Get<Appointment, Guid>(api, id))!;

            await Assert.That(appointment.Previous).IsEqualTo(AppointmentStatus.Draft);

            appointment.BackUpWith(null);
            await session.Flush(api);
        }

        await Assert.That(await RowAsync(id)).IsEqualTo("placed|draft|1|0|Happy|NULL");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EveryFlagsCombinationRoundTrips(SessionApi api)
    {
        await using var scenario = await OpenAsync();

        foreach (
            var access in new[]
            {
                Access.None,
                Access.Write,
                Access.Read | Access.Write | Access.Admin,
            }
        )
        {
            var id = await SeedAsync(scenario, api, AppointmentStatus.Draft, access);

            await using var session = scenario.OpenSession();

            await Assert
                .That((await session.Get<Appointment, Guid>(api, id))!.Access)
                .IsEqualTo(access);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CriteriaFilterByEveryStorageWithEqAndIn(SessionApi api)
    {
        await using var scenario = await OpenAsync();
        var draft = await SeedAsync(scenario, api, AppointmentStatus.Draft, Access.Read);
        var placed = await SeedAsync(
            scenario,
            api,
            AppointmentStatus.Placed,
            Access.Read | Access.Write
        );
        var noShow = await SeedAsync(scenario, api, AppointmentStatus.NoShow, Access.Admin);

        var ids = new HashSet<Guid> { draft, placed, noShow };

        await using var session = scenario.OpenSession();

        var byStatus = await ListAsync(
            session
                .Query<Appointment>()
                .Where(AppointmentColumns.Status.Eq(AppointmentStatus.Placed)),
            api
        );

        var byAnyStatus = await ListAsync(
            session
                .Query<Appointment>()
                .Where(
                    AppointmentColumns.Status.In(AppointmentStatus.Draft, AppointmentStatus.NoShow)
                ),
            api
        );

        var byAccess = await ListAsync(
            session
                .Query<Appointment>()
                .Where(AppointmentColumns.Access.Eq(Access.Read | Access.Write)),
            api
        );

        var byKind = await ListAsync(
            session.Query<Appointment>().Where(AppointmentColumns.Kind.Eq(AppointmentKind.Visit)),
            api
        );

        var byMood = await ListAsync(
            session.Query<Appointment>().Where(AppointmentColumns.Mood.Eq(Mood.Happy)),
            api
        );

        var byAnyMood = await ListAsync(
            session.Query<Appointment>().Where(AppointmentColumns.Mood.In(Mood.Happy, Mood.Sad)),
            api
        );

        await Assert.That(Mine(byStatus, ids)).IsEqualTo(Sorted(placed));
        await Assert.That(Mine(byAnyStatus, ids)).IsEqualTo(Sorted(draft, noShow));
        await Assert.That(Mine(byAccess, ids)).IsEqualTo(Sorted(placed));
        await Assert.That(Mine(byKind, ids)).IsEqualTo(Sorted(draft, placed, noShow));
        await Assert.That(Mine(byMood, ids)).IsEqualTo(Sorted(draft, placed, noShow));
        await Assert.That(Mine(byAnyMood, ids)).IsEqualTo(Sorted(draft, placed, noShow));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANativeSqlHoleBindsAnEnumAndADtoProjectsEveryEnum(SessionApi api)
    {
        await using var scenario = await OpenAsync();
        var id = await SeedAsync(
            scenario,
            api,
            AppointmentStatus.NoShow,
            Access.Read | Access.Admin
        );

        await using var session = scenario.OpenSession();

        var count = await session
            .CreateSQLQuery(
                $"SELECT count(*) FROM enum_scenarios.appointments WHERE id = {id} AND mood = {Mood.Happy} AND status = {AppointmentStatus.NoShow}"
            )
            .UniqueResult<long>(api);

        var summary = await session
            .CreateSQLQuery(
                $"SELECT status, previous, kind, access, mood, backup FROM enum_scenarios.appointments WHERE id = {id}"
            )
            .SetResultTransformer(Transformers.AliasToBean<AppointmentSummary>())
            .UniqueResult(api);

        await Assert.That(count).IsEqualTo(1L);
        await Assert.That(summary!.Status).IsEqualTo(AppointmentStatus.NoShow);
        await Assert.That(summary.Previous).IsNull();
        await Assert.That(summary.Kind).IsEqualTo(AppointmentKind.Visit);
        await Assert.That(summary.Access).IsEqualTo(Access.Read | Access.Admin);
        await Assert.That(summary.Mood).IsEqualTo(Mood.Happy);
        await Assert.That(summary.Backup).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AValueTheEnumDoesNotDeclareIsRefusedOnTheReadNamingTheColumnAndTheValue(
        SessionApi api
    )
    {
        await using var scenario = await OpenAsync();

        var text = await LegacyAsync("'nope'", 1, 0, "'Happy'");
        var kind = await LegacyAsync("'draft'", 7, 0, "'Happy'");
        var access = await LegacyAsync("'draft'", 1, 12, "'Happy'");
        var label = await LegacyAsync("'draft'", 1, 0, "'Angry'");

        await AssertRefused(
            scenario,
            api,
            text,
            "Column status of enum_scenarios.legacy_appointments holds 'nope'"
        );
        await AssertRefused(
            scenario,
            api,
            kind,
            "Column kind of enum_scenarios.legacy_appointments holds 7"
        );
        await AssertRefused(
            scenario,
            api,
            access,
            "Column access of enum_scenarios.legacy_appointments holds 12, which has bits"
        );
        await AssertRefused(
            scenario,
            api,
            label,
            "Column mood of enum_scenarios.legacy_appointments holds 'Angry'"
        );
    }

    [Test]
    public async Task TheConstraintRefusesAnOutOfRangeTextAndAcceptsADeclaredOne()
    {
        await EnsureAsync();

        var refused = await AssertViolation("status", "'nope'", CheckViolation);

        await Assert.That(refused.ConstraintName).IsEqualTo("appointments_status_enum_check");
        await Assert.That(await InsertAsync("status", "'no_show'")).IsEqualTo(1);
    }

    [Test]
    public async Task TheConstraintRefusesAnOutOfRangeIntegerAndAcceptsADeclaredOne()
    {
        await EnsureAsync();

        var refused = await AssertViolation("kind", "7", CheckViolation);

        await Assert.That(refused.ConstraintName).IsEqualTo("appointments_kind_enum_check");
        await Assert.That(await InsertAsync("kind", "2")).IsEqualTo(1);
    }

    [Test]
    public async Task TheConstraintRefusesUndeclaredFlagBitsAndAcceptsDeclaredOnes()
    {
        await EnsureAsync();

        var refused = await AssertViolation("access", "8", CheckViolation);

        await Assert.That(refused.ConstraintName).IsEqualTo("appointments_access_enum_check");
        await Assert.That(await InsertAsync("access", "7")).IsEqualTo(1);
        await Assert.That(await InsertAsync("access", "0")).IsEqualTo(1);
    }

    [Test]
    public async Task TheNativeTypeRefusesAnUndeclaredLabelAndAcceptsADeclaredOne()
    {
        await EnsureAsync();

        await AssertViolation("mood", "'Nope'", InvalidTextRepresentation);

        await Assert.That(await InsertAsync("mood", "'Sad'")).IsEqualTo(1);
    }

    [Test]
    public async Task TheFactoryExposesTheSameDdlAsTheCatalog()
    {
        await using var scenario = await OpenAsync();

        await Assert
            .That(string.Join("\n", scenario.Factory.EnumDdl().Select(statement => statement.Sql)))
            .IsEqualTo(string.Join("\n", EnumSchema.Ddl().Select(statement => statement.Sql)));
    }

    private async Task EnsureAsync() => await EnumSchema.EnsureAsync(database.DataSource);

    private async Task<EnumScenario> OpenAsync()
    {
        await EnsureAsync();

        return EnumScenario.Open(database);
    }

    private static async Task<Guid> SeedAsync(
        EnumScenario scenario,
        SessionApi api,
        AppointmentStatus status,
        Access access
    )
    {
        var id = Guid.NewGuid();

        await using var session = scenario.OpenSession();

        session.Add(new Appointment(id, status, AppointmentKind.Visit, access, Mood.Happy));
        await session.Flush(api);

        return id;
    }

    private static async Task<IList<Appointment>> ListAsync(
        ICriteria<Appointment> criteria,
        SessionApi api
    ) => api == SessionApi.Async ? await criteria.ListAsync() : criteria.List();

    private static string Mine(IList<Appointment> found, HashSet<Guid> ids) =>
        string.Join(",", found.Where(a => ids.Contains(a.Id)).Select(a => a.Id).Order());

    private static string Sorted(params Guid[] ids) => string.Join(",", ids.Order());

    private async Task<string> RowAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT status, coalesce(previous, 'NULL'), kind, access, mood::text, coalesce(backup::text, 'NULL') "
                + "FROM enum_scenarios.appointments WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        await using var reader = await command.ExecuteReaderAsync();

        await reader.ReadAsync();

        return string.Join(
            "|",
            Enumerable
                .Range(0, reader.FieldCount)
                .Select(index =>
                    Convert.ToString(reader.GetValue(index), CultureInfo.InvariantCulture)
                )
        );
    }

    private async Task<Guid> LegacyAsync(string status, int kind, int access, string mood)
    {
        var id = Guid.NewGuid();

        await using var command = database.DataSource.CreateCommand(
            $"INSERT INTO enum_scenarios.legacy_appointments (id, status, kind, access, mood) "
                + $"VALUES ($1, {status}, {kind}, {access}, {mood}::enum_scenarios.mood)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        await command.ExecuteNonQueryAsync();

        return id;
    }

    private static async Task AssertRefused(
        EnumScenario scenario,
        SessionApi api,
        Guid id,
        string message
    )
    {
        await using var session = scenario.OpenSession();

        await Assert
            .That(async () => await session.Get<LegacyAppointment, Guid>(api, id))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(message);
    }

    /// <summary>
    /// Inserts a valid row with plain SQL but for one column, which takes the given SQL expression:
    /// no Torpor session, so only the database decides.
    /// </summary>
    private async Task<int> InsertAsync(string column, string value)
    {
        var values = new Dictionary<string, string>
        {
            ["status"] = "'draft'",
            ["previous"] = "NULL",
            ["kind"] = "1",
            ["access"] = "1",
            ["mood"] = "'Happy'::enum_scenarios.mood",
            ["backup"] = "NULL",
        };

        values[column] = column == "mood" ? $"{value}::enum_scenarios.mood" : value;

        await using var command = database.DataSource.CreateCommand(
            "INSERT INTO enum_scenarios.appointments (id, status, previous, kind, access, mood, backup) "
                + $"VALUES ($1, {values["status"]}, {values["previous"]}, {values["kind"]}, {values["access"]}, {values["mood"]}, {values["backup"]})"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = Guid.NewGuid() });

        return await command.ExecuteNonQueryAsync();
    }

    private async Task<PostgresException> AssertViolation(string column, string value, string state)
    {
        var failure = await Assert
            .That(async () => await InsertAsync(column, value))
            .Throws<PostgresException>();

        await Assert.That(failure!.SqlState).IsEqualTo(state);

        return failure;
    }
}
