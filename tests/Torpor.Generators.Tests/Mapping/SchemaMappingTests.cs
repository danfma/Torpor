using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// <c>Schema(...)</c> (ADR-0002): the schema reaches the generated shape as its own part of the
/// table name, never parsed out of <c>Table(...)</c>, for every kind of member the entity maps, and
/// an unusable schema is a build error.
/// </summary>
public sealed class SchemaMappingTests
{
    private const string Domain = """
        using System;
        using System.Collections.Generic;
        using Shop.Kernel;

        namespace Shop;

        public sealed class CourseEnrollment
        {
            private Guid _id;
            private Guid _tenant;
            private string _student = "";
            private int _version;
            private IList<BilledEnrollment> _charges = new List<BilledEnrollment>();
        }

        public sealed class BilledEnrollment
        {
            private Guid _id;
            private Guid _tenant;
            private decimal _amount;
            private Reference<CourseEnrollment, Guid> _course;
        }
        """;

    private const string BilledMapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class BilledEnrollmentMapping : ClassMapping<BilledEnrollment>
        {
            public BilledEnrollmentMapping()
            {
                Schema("billing");
                Table("enrollments");
                Id<Guid>("_id");
                TenantId<Guid>("_tenant");
                Field<decimal>("_amount");
                ManyToOne<CourseEnrollment, Guid>("_course");
            }
        }
        """;

    [Test]
    public async Task TheSchemaReachesTheShapeAsItsOwnPartOfTheTableName()
    {
        var (run, output) = Run(Course("""Schema("academic"); Table("enrollments");"""));

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        await Assert
            .That(Generated(run, "CourseEnrollmentMapping"))
            .Contains("global::Torpor.Sql.TableName.From(\"academic\", \"enrollments\"),");
    }

    [Test]
    public async Task TheSchemaMayFollowTheTableAndBeAConstant()
    {
        var (run, output) = Run(
            Course(
                """Table("enrollments"); Schema(Module);""",
                "private const string Module = \"academic\";"
            )
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        await Assert
            .That(Generated(run, "CourseEnrollmentMapping"))
            .Contains("global::Torpor.Sql.TableName.From(\"academic\", \"enrollments\"),");
    }

    [Test]
    public async Task WithoutASchemaTheTableIsNotQualified()
    {
        var (run, output) = Run(Course("""Table("enrollments");"""));

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        await Assert
            .That(Generated(run, "CourseEnrollmentMapping"))
            .Contains("global::Torpor.Sql.TableName.From(\"enrollments\"),");
    }

    [Test]
    public async Task ADotInTheTableIsOneIdentifierAndNeverASchema()
    {
        var (run, output) = Run(Course("""Table("academic.enrollments");"""));

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        await Assert
            .That(Generated(run, "CourseEnrollmentMapping"))
            .Contains("global::Torpor.Sql.TableName.From(\"academic.enrollments\"),");
    }

    [Test]
    public async Task TwoEntitiesMapTheSameTableNameInTwoSchemasWithEveryKindOfMember()
    {
        var (run, output) = Run(
            Course("""Schema("academic"); Table("enrollments");"""),
            BilledMapping
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        var course = Generated(run, "CourseEnrollmentMapping");
        var billed = Generated(run, "BilledEnrollmentMapping");

        await Assert
            .That(course)
            .Contains("global::Torpor.Sql.TableName.From(\"academic\", \"enrollments\"),");

        await Assert
            .That(billed)
            .Contains("global::Torpor.Sql.TableName.From(\"billing\", \"enrollments\"),");

        // The two tables share their name, so a message of generated code names the schema too.
        await Assert.That(course).Contains("academic.enrollments");
        await Assert.That(billed).Contains("billing.enrollments");
    }

    [Test]
    [Arguments("""Schema(""); Table("enrollments");""", "TORP0019")]
    [Arguments("""Schema(" "); Table("enrollments");""", "TORP0019")]
    [Arguments("""Schema(nameof(CourseEnrollment).ToLower()); Table("enrollments");""", "TORP0002")]
    [Arguments("""Schema(42); Table("enrollments");""", "TORP0002")]
    [Arguments("""Schema("academic"); Schema("billing"); Table("enrollments");""", "TORP0044")]
    [Arguments("""Schema("academic"); Table("enrollments"); Schema("academic");""", "TORP0044")]
    public async Task AnUnusableSchemaIsOneBuildErrorAndGeneratesNothing(
        string declaration,
        string id
    )
    {
        var (run, _) = Run(Course(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo([id], CollectionOrdering.Matching);

        await Assert
            .That(run.GeneratedTrees.Any(tree => tree.FilePath.Contains("CourseEnrollmentMapping")))
            .IsFalse();
    }

    [Test]
    public async Task TheDiagnosticOfAnEmptySchemaNamesTheSchemaCall()
    {
        var (run, _) = Run(Course("""Schema(""); Table("enrollments");"""));
        var problem = run.Diagnostics.Single();

        await Assert
            .That(problem.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .Contains("'Schema'");

        await Assert
            .That(
                problem
                    .Location.SourceTree!.ToString()
                    .Substring(problem.Location.SourceSpan.Start, 10)
            )
            .IsEqualTo("Schema(\"\")");
    }

    private static string Course(string table, string members = "") => $$"""
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class CourseEnrollmentMapping : ClassMapping<CourseEnrollment>
        {
            {{members}}

            public CourseEnrollmentMapping()
            {
                {{table}}
                Id<Guid>("_id");
                TenantId<Guid>("_tenant");
                Field<string>("_student");
                Version<int>("_version");
            }
        }
        """;

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(params string[] sources)
    {
        var domain = GeneratorHarness.CompileReferenceAssembly(Domain);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationAgainst(domain, sources),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static string Generated(GeneratorDriverRunResult run, string mapping) =>
        run.GeneratedTrees.Single(tree => tree.FilePath.Contains(mapping + ".g.cs")).ToString();

    private static List<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id)];

    private static List<string> Problems(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];
}
