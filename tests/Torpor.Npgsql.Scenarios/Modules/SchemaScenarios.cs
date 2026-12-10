using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Testing.Publishing.Modules;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Modules;

/// <summary>
/// Two entities whose tables have the same name in two schemas (ADR-0002, <c>Schema</c>), against a
/// real PostgreSQL: <c>academic.enrollments</c> and <c>billing.enrollments</c>, with a real foreign
/// key across the schemas. Neither schema is on the <c>search_path</c>, so a statement that names
/// only the table finds no relation. A suite inherits them with <c>[InheritsTests]</c> and supplies
/// the database, so they run under JIT and Native AOT.
/// </summary>
public abstract class SchemaScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE SCHEMA IF NOT EXISTS academic;
        CREATE SCHEMA IF NOT EXISTS billing;
        CREATE TABLE IF NOT EXISTS academic.enrollments (
            id uuid PRIMARY KEY, student text NOT NULL, version integer NOT NULL
        );
        CREATE TABLE IF NOT EXISTS billing.enrollments (
            id uuid PRIMARY KEY, amount numeric(12, 2) NOT NULL,
            course_id uuid NOT NULL REFERENCES academic.enrollments (id)
        );
        """;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EachEntityIsWrittenToAndReadFromTheTableOfItsOwnSchema(SessionApi api)
    {
        var factory = Factory();
        var course = new CourseEnrollment(Guid.NewGuid(), "Ana");
        var charge = new BilledEnrollment(Guid.NewGuid(), 120.50m);

        course.Charge(charge);

        await using (var writer = factory.OpenSession())
        {
            writer.Add(course);
            await writer.Flush(api);
        }

        await Assert.That(await CountAsync("academic", course.Id)).IsEqualTo(1L);
        await Assert.That(await CountAsync("billing", course.Id)).IsEqualTo(0L);
        await Assert.That(await CountAsync("billing", charge.Id)).IsEqualTo(1L);
        await Assert.That(await CountAsync("academic", charge.Id)).IsEqualTo(0L);

        await using var reader = factory.OpenSession();
        var loadedCourse = (await reader.Get<CourseEnrollment, Guid>(api, course.Id))!;
        var loadedCharge = (await reader.Get<BilledEnrollment, Guid>(api, charge.Id))!;

        await Assert.That(loadedCourse.Student).IsEqualTo("Ana");
        await Assert.That(loadedCharge.Amount).IsEqualTo(120.50m);

        // The identifier of one entity is no row of the other's table, although the tables share a name.
        await Assert.That(await reader.Get<CourseEnrollment, Guid>(api, charge.Id)).IsNull();
        await Assert.That(await reader.Get<BilledEnrollment, Guid>(api, course.Id)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAssociationAcrossSchemasLoadsBothWays(SessionApi api)
    {
        var (course, first, second) = await SeedAsync("Bruno", 10m, 20m);
        var factory = Factory();

        await using (var fromChild = factory.OpenSession())
        {
            var charge = (await fromChild.Get<BilledEnrollment, Guid>(api, first))!;

            // The many-to-one holds the key only; a get by id in academic loads the target, from a row of billing.
            await Assert.That(charge.CourseId).IsEqualTo(course);

            var target = (await fromChild.Get<CourseEnrollment, Guid>(api, charge.CourseId))!;

            await Assert.That(target.Student).IsEqualTo("Bruno");
        }

        await using var fromParent = factory.OpenSession();
        var loaded = (await fromParent.Get<CourseEnrollment, Guid>(api, course))!;

        // The collection: a select by the foreign key in billing, for an owner in academic.
        await fromParent.InitializeAsync(loaded.Charges);

        await Assert
            .That(
                loaded
                    .Charges.Select(charge => charge.Id)
                    .Order()
                    .SequenceEqual(new[] { first, second }.Order())
            )
            .IsTrue();

        await Assert
            .That(loaded.Charges.All(charge => ReferenceEquals(charge.Course, loaded)))
            .IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACriteriaQueryFiltersOrdersPagesAndCountsInItsOwnSchema(SessionApi api)
    {
        var (course, _, second) = await SeedAsync("Carla", 10m, 20m);

        _ = await SeedAsync("Carla", 99m, 98m);

        await using var session = Factory().OpenSession();

        var charges = session
            .Query<BilledEnrollment>()
            .Where(BilledEnrollmentColumns.CourseId.Eq(course));

        var top = charges.OrderBy(BilledEnrollmentColumns.Amount.Desc()).Take(1);
        var page = api == SessionApi.Async ? await top.ListAsync() : top.List();
        var count = api == SessionApi.Async ? await charges.CountAsync() : charges.Count();

        await Assert.That(page.Count).IsEqualTo(1);
        await Assert.That(page[0].Id).IsEqualTo(second);
        await Assert.That(page[0].Amount).IsEqualTo(20m);
        await Assert.That(count).IsEqualTo(2L);

        var courses = session
            .Query<CourseEnrollment>()
            .Where(CourseEnrollmentColumns.Id.Eq(course))
            .Where(CourseEnrollmentColumns.Student.Like("Car%"));

        var unique =
            api == SessionApi.Async ? await courses.UniqueResultAsync() : courses.UniqueResult();

        await Assert.That(unique!.Id).IsEqualTo(course);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AVersionedUpdateAndACascadedDeleteWriteToBothSchemas(SessionApi api)
    {
        var (course, first, second) = await SeedAsync("Dora", 10m, 20m);
        var factory = Factory();

        await using (var session = factory.OpenSession())
        {
            var loaded = (await session.Get<CourseEnrollment, Guid>(api, course))!;

            loaded.Rename("Dora Lima");
            await session.Flush(api);

            await Assert.That(loaded.Version).IsEqualTo(1);
        }

        await Assert.That(await StudentAsync(course)).IsEqualTo("Dora Lima");
        await Assert.That(await VersionAsync(course)).IsEqualTo(1);

        await using (var stale = factory.OpenSession())
        {
            var loaded = (await stale.Get<CourseEnrollment, Guid>(api, course))!;

            await ExecuteAsync(
                "UPDATE academic.enrollments SET version = version + 1 WHERE id = $1",
                course
            );

            loaded.Rename("lost update");

            await Assert
                .That(async () => await stale.Flush(api))
                .Throws<StaleObjectStateException>();
        }

        await using (var session = factory.OpenSession())
        {
            var loaded = (await session.Get<CourseEnrollment, Guid>(api, course))!;

            // The delete cascades to the children in billing first, or the foreign key refuses it.
            session.Delete(loaded);
            await session.Flush(api);
        }

        await Assert.That(await CountAsync("academic", course)).IsEqualTo(0L);
        await Assert.That(await CountAsync("billing", first)).IsEqualTo(0L);
        await Assert.That(await CountAsync("billing", second)).IsEqualTo(0L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NativeAddEntityTracksARowOfASchemaQualifiedTable(SessionApi api)
    {
        var (course, _, _) = await SeedAsync("Eva", 10m, 20m);

        await using var session = Factory().OpenSession();

        var courses = await session
            .CreateSQLQuery($"SELECT * FROM academic.enrollments WHERE id = {course}")
            .AddEntity<CourseEnrollment>()
            .List(api);

        await Assert.That(courses.Count).IsEqualTo(1);

        var tracked = courses[0]!;

        await Assert
            .That(ReferenceEquals(await session.Get<CourseEnrollment, Guid>(api, course), tracked))
            .IsTrue();

        tracked.Rename("Eva Reis");
        await session.Flush(api);

        await Assert.That(await StudentAsync(course)).IsEqualTo("Eva Reis");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyVersionedCoursesChangedBeforeTheirChargesLoadFlushOneVersionBumpEach(
        SessionApi api
    )
    {
        var first = await SeedAsync("Fabio", 10m, 20m);
        var second = await SeedAsync("Gina", 30m, 40m);
        var third = await SeedAsync("Hugo", 50m, 60m);
        var ids = new[] { first.Course, second.Course, third.Course };

        await using var session = Factory().OpenSession();

        var query = session
            .Query<CourseEnrollment>()
            .Where(CourseEnrollmentColumns.Id.In(ids))
            .OrderBy(CourseEnrollmentColumns.Student);

        var courses = api == SessionApi.Async ? await query.ListAsync() : query.List();

        foreach (var course in courses)
        {
            course.Rename(course.Student + " Jr");

            await session.Initialize(api, course.Charges);
        }

        await Assert.That(courses.Select(course => course.Charges.Count()).Sum()).IsEqualTo(6);

        foreach (var course in courses)
        {
            await Assert
                .That(course.Charges.All(charge => ReferenceEquals(charge.Course, course)))
                .IsTrue();
        }

        await session.Flush(api);

        await Assert.That(courses.All(course => course.Version == 1)).IsTrue();
        await Assert.That(await StudentAsync(first.Course)).IsEqualTo("Fabio Jr");
        await Assert.That(await StudentAsync(third.Course)).IsEqualTo("Hugo Jr");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ManyChargesListedAcrossTwoCoursesShareOneInstancePerCourse(SessionApi api)
    {
        var first = await SeedAsync("Iara", 10m, 20m);
        var second = await SeedAsync("Joao", 30m, 40m);

        await using var session = Factory().OpenSession();

        var query = session
            .Query<BilledEnrollment>()
            .Where(BilledEnrollmentColumns.CourseId.In(first.Course, second.Course));

        var charges = api == SessionApi.Async ? await query.ListAsync() : query.List();
        var keys = charges.Select(charge => charge.CourseId).Distinct().ToList();

        await Assert.That(charges.Count).IsEqualTo(4);
        await Assert.That(keys.Count).IsEqualTo(2);

        // Each course loads once and is the one instance every charge's key resolves to.
        foreach (var key in keys)
        {
            var course = (await session.Get<CourseEnrollment, Guid>(api, key))!;

            await Assert
                .That(await session.Get<CourseEnrollment, Guid>(api, key))
                .IsSameReferenceAs(course);
        }
    }

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), static catalog =>
        {
            catalog.Add<
                CourseEnrollmentPersistence,
                CourseEnrollment,
                Guid,
                CourseEnrollmentSnapshot
            >();

            catalog.Add<
                BilledEnrollmentPersistence,
                BilledEnrollment,
                Guid,
                BilledEnrollmentSnapshot
            >();
        });

    /// <summary>One course with two charges, written with plain Npgsql outside the session under test.</summary>
    private async Task<(Guid Course, Guid First, Guid Second)> SeedAsync(
        string student,
        decimal firstAmount,
        decimal secondAmount
    )
    {
        var seeded = (Course: Guid.NewGuid(), First: Guid.NewGuid(), Second: Guid.NewGuid());

        await ExecuteAsync(
            "INSERT INTO academic.enrollments (id, student, version) VALUES ($1, $2, 0)",
            seeded.Course,
            student
        );

        await ExecuteAsync(
            "INSERT INTO billing.enrollments (id, amount, course_id) VALUES ($1, $2, $3), ($4, $5, $3)",
            seeded.First,
            firstAmount,
            seeded.Course,
            seeded.Second,
            secondAmount
        );

        return seeded;
    }

    private async Task<long> CountAsync(string schema, Guid id) =>
        (long)(await ScalarAsync($"SELECT count(*) FROM {schema}.enrollments WHERE id = $1", id))!;

    private async Task<string?> StudentAsync(Guid id) =>
        (string?)await ScalarAsync("SELECT student FROM academic.enrollments WHERE id = $1", id);

    private async Task<int> VersionAsync(Guid id) =>
        (int)(await ScalarAsync("SELECT version FROM academic.enrollments WHERE id = $1", id))!;

    private async Task<object?> ScalarAsync(string sql, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return await command.ExecuteScalarAsync();
    }

    private async Task ExecuteAsync(string sql, params object[] values)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        foreach (var value in values)
        {
            command.Parameters.Add(Parameter(value));
        }

        await command.ExecuteNonQueryAsync();
    }

    /// <summary>A typed parameter: the slim data source of the scenarios resolves no type from <c>object</c>.</summary>
    private static NpgsqlParameter Parameter(object value) =>
        value switch
        {
            Guid guid => new NpgsqlParameter<Guid> { TypedValue = guid },
            string text => new NpgsqlParameter<string> { TypedValue = text },
            decimal number => new NpgsqlParameter<decimal> { TypedValue = number },
            _ => throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "Unsupported seed value."
            ),
        };
}
