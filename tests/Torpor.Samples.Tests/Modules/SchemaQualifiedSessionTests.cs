using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Publishing.Modules;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Modules;

/// <summary>
/// Two entities whose tables have the same name in two schemas (ADR-0002, <c>Schema</c>), over the
/// fake database: every statement the session generates names the schema and the table as two
/// quoted identifiers, for loads, associations, collections, versioned and tenant-scoped writes and
/// criteria; native SQL stays the user's own text.
/// </summary>
public sealed class SchemaQualifiedSessionTests
{
    private const string SelectCourse =
        "SELECT \"id\", \"student\", \"version\" FROM \"academic\".\"enrollments\" WHERE \"id\" = $1";

    private const string SelectBilled =
        "SELECT \"id\", \"amount\", \"course_id\" FROM \"billing\".\"enrollments\" WHERE \"id\" = $1";

    private const string SelectChargesOfCourse =
        "SELECT \"id\", \"amount\", \"course_id\" FROM \"billing\".\"enrollments\" WHERE \"course_id\" = $1";

    private const string InsertCourse =
        "INSERT INTO \"academic\".\"enrollments\" (\"id\", \"student\", \"version\") VALUES ($1, $2, $3)";

    private const string InsertBilled =
        "INSERT INTO \"billing\".\"enrollments\" (\"id\", \"amount\", \"course_id\") VALUES ($1, $2, $3)";

    private const string UpdateCourse =
        "UPDATE \"academic\".\"enrollments\" SET \"student\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4";

    private const string DeleteCourse =
        "DELETE FROM \"academic\".\"enrollments\" WHERE \"id\" = $1 AND \"version\" = $2";

    private const string DeleteBilled = "DELETE FROM \"billing\".\"enrollments\" WHERE \"id\" = $1";

    private static readonly Guid CourseId = Guid.Parse("a0000000-0000-0000-0000-00000000000a");
    private static readonly Guid BilledId = Guid.Parse("b0000000-0000-0000-0000-00000000000b");
    private static readonly Guid ScholarshipId = Guid.Parse("c0000000-0000-0000-0000-00000000000c");
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GetSelectsFromTheSchemaOfEachEntity(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(CourseRow("Ana"));
        scenario.Database.ReturnsRow(BilledRow(120m));

        await using var session = scenario.Factory.OpenSession();
        var course = await session.Get<CourseEnrollment, Guid>(api, CourseId);
        var billed = await session.Get<BilledEnrollment, Guid>(api, BilledId);

        await Assert.That(course!.Student).IsEqualTo("Ana");
        await Assert.That(billed!.Amount).IsEqualTo(120m);
        await Assert.That(Sql(scenario)).IsEqualTo(Lines(SelectCourse, SelectBilled));
    }

    [Test]
    public async Task LoadingTheTargetOfAManyToOneAcrossSchemasReadsTheTargetsSchema()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BilledRow(120m));
        scenario.Database.ReturnsRow(CourseRow("Ana"));

        await using var session = scenario.Factory.OpenSession();
        var billed = session.Get<BilledEnrollment, Guid>(BilledId)!;
        var course = session.Get<CourseEnrollment, Guid>(billed.CourseId)!;

        await Assert.That(course.Student).IsEqualTo("Ana");
        await Assert.That(Sql(scenario)).IsEqualTo(Lines(SelectBilled, SelectCourse));
    }

    [Test]
    public async Task ACollectionLoadsItsChildrenFromTheChildsSchema()
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(CourseRow("Ana"));
        scenario.Database.ReturnsRow(BilledRow(120m));

        await using var session = scenario.Factory.OpenSession();
        var course = session.Get<CourseEnrollment, Guid>(CourseId)!;
        var charges = course.Charges.ToList();

        await Assert.That(charges).Count().IsEqualTo(1);
        await Assert.That(ReferenceEquals(charges[0].Course, course)).IsTrue();
        await Assert.That(Sql(scenario)).IsEqualTo(Lines(SelectCourse, SelectChargesOfCourse));
        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo($"Guid:{CourseId}");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFlushInsertsTheParentAndItsCascadedChildIntoTheirOwnSchemas(SessionApi api)
    {
        var scenario = Open();
        var course = new CourseEnrollment(CourseId, "Ana");

        course.Charge(new BilledEnrollment(BilledId, 120m));

        await using var session = scenario.Factory.OpenSession();

        session.Add(course);
        await session.Flush(api);

        await Assert.That(Sql(scenario)).IsEqualTo(Lines(InsertCourse, InsertBilled));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AVersionedUpdateAndDeleteCheckTheVersionInTheEntitysSchema(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(CourseRow("Ana"));

        await using var session = scenario.Factory.OpenSession();
        var course = (await session.Get<CourseEnrollment, Guid>(api, CourseId))!;

        course.Rename("Ana Maria");
        await session.Flush(api);

        scenario.Database.ReturnsRow(BilledRow(120m));
        session.Delete(course);
        await session.Flush(api);

        await Assert.That(course.Version).IsEqualTo(1);

        await Assert
            .That(Sql(scenario))
            .IsEqualTo(
                Lines(SelectCourse, UpdateCourse, SelectChargesOfCourse, DeleteBilled, DeleteCourse)
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACriteriaQueryListsAndCountsInTheEntitysSchema(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BilledRow(120m));
        scenario.Database.ReturnsRow([("count", 1L)]);

        await using var session = scenario.Factory.OpenSession();

        var query = session
            .Query<BilledEnrollment>()
            .Where(BilledEnrollmentColumns.CourseId.Eq(CourseId))
            .OrderBy(BilledEnrollmentColumns.Amount.Desc())
            .Take(5);

        var list = api == SessionApi.Async ? await query.ListAsync() : query.List();
        var count = api == SessionApi.Async ? await query.CountAsync() : query.Count();

        await Assert.That(list).Count().IsEqualTo(1);
        await Assert.That(count).IsEqualTo(1L);

        await Assert
            .That(Sql(scenario))
            .IsEqualTo(
                Lines(
                    "SELECT \"id\", \"amount\", \"course_id\" FROM \"billing\".\"enrollments\" WHERE \"course_id\" = $1 ORDER BY \"amount\" DESC LIMIT $2",
                    "SELECT COUNT(*) FROM \"billing\".\"enrollments\" WHERE \"course_id\" = $1"
                )
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATenantScopedEntityKeepsItsTenantPredicateInItsSchema(SessionApi api)
    {
        var scenario = new SessionScenario(register: static catalog =>
            catalog.Add<ScholarshipPersistence, Scholarship, Guid, ScholarshipSnapshot>()
        );

        scenario.Database.ReturnsRow([
            ("id", ScholarshipId),
            ("tenant_id", Tenant),
            ("title", "Merit"),
        ]);

        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var scholarship = (await session.Get<Scholarship, Guid>(api, ScholarshipId))!;

        scholarship.Retitle("Need");
        await session.Flush(api);
        session.Delete(scholarship);
        session.Add(new Scholarship(Guid.Parse("c0000000-0000-0000-0000-00000000000d"), "New"));
        await session.Flush(api);

        await Assert
            .That(Sql(scenario))
            .IsEqualTo(
                Lines(
                    "SELECT \"id\", \"tenant_id\", \"title\" FROM \"academic\".\"scholarships\" WHERE \"id\" = $1 AND \"tenant_id\" = $2",
                    "UPDATE \"academic\".\"scholarships\" SET \"title\" = $1 WHERE \"id\" = $2 AND \"tenant_id\" = $3",
                    "INSERT INTO \"academic\".\"scholarships\" (\"id\", \"tenant_id\", \"title\") VALUES ($1, $2, $3)",
                    "DELETE FROM \"academic\".\"scholarships\" WHERE \"id\" = $1 AND \"tenant_id\" = $2"
                )
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NativeAddEntityHydratesAndTracksASchemaQualifiedEntity(SessionApi api)
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(CourseRow("Ana"));

        await using var session = scenario.Factory.OpenSession();

        var courses = await session
            .CreateSQLQuery($"SELECT * FROM academic.enrollments WHERE student = {"Ana"}")
            .AddEntity<CourseEnrollment>()
            .List(api);

        await Assert.That(courses).Count().IsEqualTo(1);
        await Assert.That(courses[0]!.Student).IsEqualTo("Ana");

        // Tracked: the get by id is answered by the identity map, and a change is written to the schema.
        await Assert
            .That(
                ReferenceEquals(
                    await session.Get<CourseEnrollment, Guid>(api, CourseId),
                    courses[0]
                )
            )
            .IsTrue();

        courses[0]!.Rename("Ana Maria");
        await session.Flush(api);

        await Assert
            .That(Sql(scenario))
            .IsEqualTo(
                Lines("SELECT * FROM academic.enrollments WHERE student = $1", UpdateCourse)
            );
    }

    private static SessionScenario Open() =>
        new(register: static catalog =>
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

    /// <summary>The statements the session sent, one per line (a string: collection equivalence is not AOT-compatible).</summary>
    private static string Sql(SessionScenario scenario) =>
        Lines([.. scenario.Database.Commands.Select(command => command.Sql)]);

    private static string Lines(params string[] statements) => string.Join("\n", statements);

    private static (string Name, object? Value)[] CourseRow(string student) =>
        [("id", CourseId), ("student", student), ("version", 0)];

    private static (string Name, object? Value)[] BilledRow(decimal amount) =>
        [("id", BilledId), ("amount", amount), ("course_id", CourseId)];
}
