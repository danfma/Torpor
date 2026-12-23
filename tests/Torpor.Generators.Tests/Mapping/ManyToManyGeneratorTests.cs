using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Mapping;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>Many-to-many collections through a join table (ADR-0035): emission and TORP0170 to TORP0183.</summary>
public sealed class ManyToManyGeneratorTests
{
    private const string Domain = """
        using System.Collections.Generic;

        namespace Sample;

        public sealed class Course
        {
            private long _id;
            private IList<Tag> _tags;
            private IList<Tag> _more;
            private IList<Course> _related;
            private IList<string> _notes;
        }

        public sealed class Tag
        {
            private long _id;
            private IList<Course> _courses;
            private IList<Course> _again;
        }

        public sealed class Stray { private long _id; }
        """;

    private const string Tags = """
        ManyToMany<Tag>("_tags").Table("course_tags").Key("course_id").ManyToMany("tag_id");
        """;

    private const string Courses = """
        ManyToMany<Course>("_courses").Inverse("_tags");
        """;

    [Test]
    public async Task RunWithBothSidesEmitsEdgesDescriptorsAndRefusals()
    {
        var (run, output) = Run(Mappings(Tags, Courses));

        await Assert.That(Errors(run, output)).IsEmpty();

        var course = Generated(run, "CourseMapping.g.cs");
        var tag = Generated(run, "TagMapping.g.cs");

        await Assert.That(course).Contains("ManyToManyEdge.Owning(typeof(");
        await Assert.That(course).Contains("KeyColumns.Of(\"course_id\"), ");
        await Assert.That(course).Contains("CollectionAttachment.EnsureAdoptable(");
        await Assert.That(course).Contains("CollectionAttachment.Attach(ref ");
        await Assert.That(course).Contains("cascade.VisitManyToMany<global::Sample.Tag>(0, ref ");
        await Assert.That(tag).Contains("ManyToManyEdge.Inverse(typeof(");
        await Assert.That(tag).Contains("cascade.VisitManyToMany<global::Sample.Course>(0, ref ");

        // The inverse side takes the table with the key columns swapped.
        await Assert
            .That(tag)
            .Contains(
                "\"_tags\", global::Torpor.Sql.TableName.From(\"course_tags\"), "
                    + "global::Torpor.Sql.KeyColumns.Of(\"tag_id\"), global::Torpor.Sql.KeyColumns.Of(\"course_id\"))"
            );

        await Assert
            .That(string.Join('\n', run.Results[0].GeneratedSources.Select(s => s.SourceText)))
            .Contains("ManyToManyAssociation<global::Sample.Course, global::Sample.Tag> Tags =");
    }

    [Test]
    public async Task RunWithTwoCollectionsNumbersEachLoaderAndCheck()
    {
        var (run, output) = Run(
            Mappings(
                Tags
                    + """
                    ManyToMany<Tag>("_more").Table("course_more").Key("course_id").ManyToMany("tag_id");
                    """
            )
        );

        await Assert.That(Errors(run, output)).IsEmpty();

        var course = Generated(run, "CourseMapping.g.cs");

        await Assert
            .That(course)
            .Contains("var join0 = loaders.ManyToMany<global::Sample.Tag>(0);");

        await Assert
            .That(course)
            .Contains("var join1 = loaders.ManyToMany<global::Sample.Tag>(1);");

        await Assert.That(course).Contains("entity, join0, origin);");
        await Assert.That(course).Contains("entity, join1, origin);");
        await Assert.That(course).Contains("cascade.VisitManyToMany<global::Sample.Tag>(0, ref ");
        await Assert.That(course).Contains("cascade.VisitManyToMany<global::Sample.Tag>(1, ref ");
    }

    [Test]
    public async Task RunWithModifiersEmitsThemOnTheEdge()
    {
        var (run, output) = Run(
            Mappings(
                """
                ManyToMany<Tag>("_tags").Schema("links").Table("course_tags").Key("course_id")
                    .ManyToMany("tag_id").BatchSize(16).Cascade(Cascade.Persist).OptimisticLock(false);
                """
            )
        );

        await Assert.That(Errors(run, output)).IsEmpty();

        var course = Generated(run, "CourseMapping.g.cs");

        await Assert.That(course).Contains("TableName.From(\"links\", \"course_tags\")");
        await Assert.That(course).Contains("BatchSize.From(16)");
        await Assert.That(course).Contains("cascade: (global::Torpor.Mapping.Cascade)1");
        await Assert.That(course).Contains("optimisticLock: false");
    }

    [Test]
    public async Task RunWithATenantOwnerDefaultsTheJoinTenantColumnToTheOwners()
    {
        const string tenant = "TenantId<System.Guid>(\"_tenant\").Column(\"tenant_id\");";

        var domain = Domain.Replace(
            "private long _id;",
            "private long _id; private System.Guid _tenant;"
        );

        var (run, output) = RunRaw(
            domain,
            Mappings(Tags, Courses, courseExtra: tenant, tagExtra: tenant)
        );

        await Assert.That(Errors(run, output)).IsEmpty();

        await Assert
            .That(Generated(run, "CourseMapping.g.cs"))
            .Contains("tenantColumn: \"tenant_id\"");

        await Assert
            .That(Generated(run, "TagMapping.g.cs"))
            .Contains("tenantColumn: \"tenant_id\"");
    }

    [Test]
    public async Task RunWithACompositeKeySharingTheTenantColumnIsAccepted()
    {
        var (run, output) = RunRaw(
            Composite("long"),
            CompositeMappings(
                ".Key(\"tenant_id\", \"owner_id\").ManyToMany(\"tenant_id\", \"tag_id\")"
            )
        );

        await Assert.That(Errors(run, output)).IsEmpty();
    }

    [Test]
    public async Task RunWithASharedColumnOfTwoTypesReportsTORP0175()
    {
        var (run, _) = RunRaw(
            Composite("int"),
            CompositeMappings(
                ".Key(\"tenant_id\", \"owner_id\").ManyToMany(\"tenant_id\", \"tag_id\")"
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0175"], CollectionOrdering.Any);
    }

    [Test]
    public async Task RunWhenOneSideIsOnlySharedColumnsReportsTORP0174()
    {
        var (run, _) = RunRaw(
            Composite("long"),
            CompositeMappings(".Key(\"a\", \"b\").ManyToMany(\"a\", \"b\")")
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0174"], CollectionOrdering.Any);
    }

    [Test]
    [Arguments(
        "ManyToMany<Stray>(\"_tags\")",
        "TORP0170",
        "Table(\"t\").Key(\"a\").ManyToMany(\"b\")"
    )]
    [Arguments("ManyToMany<Tag>(\"_tags\")", "TORP0171", "Key(\"a\").ManyToMany(\"b\")")]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0171",
        "Table(\" \").Key(\"a\").ManyToMany(\"b\")"
    )]
    [Arguments("ManyToMany<Tag>(\"_tags\")", "TORP0172", "Table(\"t\").ManyToMany(\"b\")")]
    [Arguments("ManyToMany<Tag>(\"_tags\")", "TORP0172", "Table(\"t\").Key(\"a\")")]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0173",
        "Table(\"t\").Key(\"a\", \"c\").ManyToMany(\"b\")"
    )]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0174",
        "Table(\"t\").Key(\"a\").ManyToMany(\"A\")"
    )]
    [Arguments(
        "ManyToMany<Course>(\"_related\")",
        "TORP0174",
        "Table(\"t\").Key(\"a\").ManyToMany(\"a\")"
    )]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0176",
        "Table(\"tags\").Key(\"a\").ManyToMany(\"b\")"
    )]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0176",
        "Table(\"Tags\").Key(\"a\").ManyToMany(\"b\")"
    )]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0178",
        "Table(\"t\").Key(\"a\").ManyToMany(\"b\").Cascade(Cascade.Remove)"
    )]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0178",
        "Table(\"t\").Key(\"a\").ManyToMany(\"b\").Cascade(Cascade.DeleteOrphans)"
    )]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0178",
        "Table(\"t\").Key(\"a\").ManyToMany(\"b\").Cascade(Cascade.All)"
    )]
    [Arguments(
        "var style = Cascade.Persist; ManyToMany<Tag>(\"_tags\")",
        "TORP0178",
        "Table(\"t\").Key(\"a\").ManyToMany(\"b\").Cascade(style)"
    )]
    [Arguments(
        "var on = true; ManyToMany<Tag>(\"_tags\")",
        "TORP0179",
        "Table(\"t\").Key(\"a\").ManyToMany(\"b\").OptimisticLock(on)"
    )]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0181",
        "Table(\"t\").Key(\"a\").ManyToMany(\"b\").Schema(\"\")"
    )]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0181",
        "Table(\"t\").Key(\"a\").ManyToMany(\"b\").TenantColumn(\"c\")"
    )]
    [Arguments(
        "ManyToMany<Tag>(\"_tags\")",
        "TORP0183",
        "Table(\"t\").Key(\"a\").ManyToMany(\"b\").BatchSize(0)"
    )]
    [Arguments(
        "var size = 2; ManyToMany<Tag>(\"_tags\")",
        "TORP0183",
        "Table(\"t\").Key(\"a\").ManyToMany(\"b\").BatchSize(size)"
    )]
    public async Task RunWithAnInvalidOwningMappingReportsIt(
        string collection,
        string id,
        string modifiers
    )
    {
        var (run, _) = Run(Mappings($"{collection}.{modifiers};"));

        // Statements such as a local are refused too; only the rules of this ADR are compared.
        await Assert
            .That(Ids(run).Where(found => found != "TORP0001").Distinct())
            .IsEquivalentTo([id], CollectionOrdering.Any);
    }

    [Test]
    [Arguments("ManyToMany<Course>(\"_courses\").Inverse(\"_missing\");", "TORP0177")]
    [Arguments("ManyToMany<Course>(\"_courses\").Inverse(\"_tags\").Table(\"t\");", "TORP0171")]
    [Arguments("ManyToMany<Course>(\"_courses\").Inverse(\"_tags\").Schema(\"s\");", "TORP0171")]
    [Arguments("ManyToMany<Course>(\"_courses\").Inverse(\"_tags\").Key(\"a\");", "TORP0172")]
    [Arguments(
        "ManyToMany<Course>(\"_courses\").Inverse(\"_tags\").ManyToMany(\"a\");",
        "TORP0172"
    )]
    [Arguments(
        "ManyToMany<Course>(\"_courses\").Inverse(\"_tags\").TenantColumn(\"a\");",
        "TORP0181"
    )]
    [Arguments(
        "ManyToMany<Course>(\"_courses\").Inverse(\"_tags\").OptimisticLock(true);",
        "TORP0179"
    )]
    [Arguments(
        "ManyToMany<Course>(\"_courses\").Inverse(\"_tags\").Cascade(Cascade.Persist);",
        "TORP0178"
    )]
    [Arguments(
        "ManyToMany<Course>(\"_courses\").Inverse(\"_tags\"); ManyToMany<Course>(\"_again\").Inverse(\"_tags\");",
        "TORP0182"
    )]
    public async Task RunWithAnInvalidInverseMappingReportsIt(string inverse, string id)
    {
        var (run, _) = Run(Mappings(Tags, inverse));

        await Assert.That(Ids(run)).IsEquivalentTo([id], CollectionOrdering.Any);
    }

    [Test]
    public async Task RunWithAnInverseOfAnInverseReportsTORP0177()
    {
        var (run, _) = Run(Mappings("ManyToMany<Tag>(\"_tags\").Inverse(\"_courses\");", Courses));

        await Assert.That(Ids(run).Distinct()).IsEquivalentTo(["TORP0177"], CollectionOrdering.Any);
    }

    [Test]
    public async Task RunWithAnInverseOnTheRootOfASubclassTargetReportsTORP0177()
    {
        var domain = """
            using System.Collections.Generic;

            namespace Sample;

            public class Payment
            {
                private long _id;
                private IList<Invoice> _invoices;
            }

            public sealed class CardPayment : Payment { }

            public sealed class Invoice
            {
                private long _id;
                private IList<CardPayment> _cards;
            }
            """;

        var mappings = """
            using Torpor.Mapping;

            namespace Sample;

            internal sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<long>("_id").Column("id");
                    Discriminator<int>("kind");
                    DiscriminatorValue(1);
                    ManyToMany<Invoice>("_invoices").Inverse("_cards");
                }
            }

            internal sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue(2);
                }
            }

            internal sealed class InvoiceMapping : ClassMapping<Invoice>
            {
                public InvoiceMapping()
                {
                    Table("invoices");
                    Id<long>("_id").Column("id");
                    ManyToMany<CardPayment>("_cards")
                        .Table("invoice_cards")
                        .Key("invoice_id")
                        .ManyToMany("payment_id");
                }
            }
            """;

        var (run, _) = RunRaw(domain, mappings);

        await Assert.That(Ids(run)).Contains("TORP0177");
    }

    [Test]
    public async Task RunWithAnInverseOfARejectedOwnerReportsOnlyTheOwnersDiagnostic()
    {
        var (run, _) = Run(
            Mappings(
                "ManyToMany<Tag>(\"_tags\").Table(\"t\").Key(\"a\").ManyToMany(\"a\");",
                Courses
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0174"], CollectionOrdering.Any);
    }

    [Test]
    public async Task RunWithTheSameTargetAndTableTwiceReportsTORP0182()
    {
        var (run, _) = Run(
            Mappings(
                Tags
                    + " ManyToMany<Tag>(\"_more\").Table(\"course_tags\").Key(\"course_id\").ManyToMany(\"tag_id\");"
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0182"], CollectionOrdering.Any);
    }

    [Test]
    public async Task RunWithAJoinTableOfAnElementCollectionReportsTORP0176()
    {
        var (run, _) = Run(
            Mappings(
                Tags,
                courseExtra: "Bag<string>(\"_notes\").Table(\"course_tags\").Key(\"course_id\").Element(e => e.Column(\"note\"));"
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0176"], CollectionOrdering.Any);
    }

    [Test]
    public async Task RunWithABagAndAManyToManyOfOneGeneratedNameReportsIt()
    {
        var domain = Domain.Replace("private IList<string> _notes;", "private IList<string> tags;");

        var (run, _) = RunRaw(
            domain,
            Mappings(
                Tags,
                courseExtra: "Bag<string>(\"tags\").Table(\"course_notes\").Key(\"course_id\").Element(e => e.Column(\"note\"));"
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0008"], CollectionOrdering.Any);
        await Assert.That(Ids(run)).DoesNotContain("CS8785");

        await Assert
            .That(run.Results[0].GeneratedSources.Any(s => s.HintName == "CourseMapping.g.cs"))
            .IsFalse();
    }

    [Test]
    [Arguments("ManyToMany<Label>(\"_tags\").Table(\"t\").Key(\"a\").ManyToMany(\"b\");")]
    [Arguments("Bag<string>(\"_tags\").Table(\"t\").Key(\"a\").Element(e => e.Column(\"tag\"));")]
    public async Task RunWithASubclassMemberNamedAsARootCollectionReportsTORP0008(string collection)
    {
        var domain = """
            using System.Collections.Generic;

            namespace Sample;

            public class Entry
            {
                private long _id;
                private IList<{{member}}> _tags;
            }

            public sealed class Note : Entry
            {
                private int Tags;
            }

            public sealed class Label { private long _id; }
            """.Replace(
            "{{member}}",
            collection.StartsWith("Bag", StringComparison.Ordinal) ? "string" : "Label"
        );

        var mappings = $$"""
            using Torpor.Mapping;

            namespace Sample;

            internal sealed class EntryMapping : ClassMapping<Entry>
            {
                public EntryMapping()
                {
                    Table("entries");
                    Id<long>("_id").Column("id");
                    Discriminator<int>("kind");
                    DiscriminatorValue(1);
                    {{collection}}
                }
            }

            internal sealed class NoteMapping : SubclassMapping<Note>
            {
                public NoteMapping()
                {
                    DiscriminatorValue(2);
                    Field<int>("Tags").Column("note_tags");
                }
            }

            internal sealed class LabelMapping : ClassMapping<Label>
            {
                public LabelMapping()
                {
                    Table("labels");
                    Id<long>("_id").Column("id");
                }
            }
            """;

        var (run, _) = RunRaw(domain, mappings);

        await Assert.That(Ids(run)).Contains("TORP0008");
    }

    [Test]
    public async Task RunWithTwoOwnersOfOneJoinTableReportsTORP0176OnBoth()
    {
        var (run, _) = Run(
            Mappings(
                Tags,
                "ManyToMany<Course>(\"_courses\").Table(\"course_tags\").Key(\"tag_id\").ManyToMany(\"course_id\");"
            )
        );

        await Assert
            .That(Ids(run))
            .IsEquivalentTo(["TORP0176", "TORP0176"], CollectionOrdering.Any);
    }

    [Test]
    public async Task RunWithAGlobalOwnerOfATenantTargetReportsTORP0180OnBothSides()
    {
        var domain = Domain.Replace(
            "public sealed class Tag\n{",
            "public sealed class Tag\n{\n    private System.Guid _tenant;"
        );

        const string tenant = "TenantId<System.Guid>(\"_tenant\").Column(\"tenant_id\");";

        var (owning, _) = RunRaw(domain, Mappings(Tags, tagExtra: tenant));

        await Assert.That(Ids(owning)).IsEquivalentTo(["TORP0180"], CollectionOrdering.Any);

        // The inverse side of a tenant owner sits on the global entity.
        var (inverse, _) = RunRaw(
            domain,
            Mappings(
                "ManyToMany<Tag>(\"_tags\").Inverse(\"_courses\");",
                "ManyToMany<Course>(\"_courses\").Table(\"t\").Key(\"a\").ManyToMany(\"b\");",
                tagExtra: tenant
            )
        );

        await Assert.That(Ids(inverse)).IsEquivalentTo(["TORP0180"], CollectionOrdering.Any);
    }

    [Test]
    public async Task RunWithATenantColumnNamedAsAKeyColumnReportsTORP0181()
    {
        const string tenant = "TenantId<System.Guid>(\"_tenant\").Column(\"tenant_id\");";

        var domain = Domain.Replace(
            "private long _id;",
            "private long _id; private System.Guid _tenant;"
        );

        var (run, _) = RunRaw(
            domain,
            Mappings(
                "ManyToMany<Tag>(\"_tags\").Table(\"t\").Key(\"tenant_id\").ManyToMany(\"b\");",
                courseExtra: tenant,
                tagExtra: tenant
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0181"], CollectionOrdering.Any);
    }

    [Test]
    public async Task RunWhileTheMappingIsHalfTypedDoesNotCrash()
    {
        var partial = new[]
        {
            "ManyToMany<>(\"_tags\");",
            "ManyToMany<Missing>(\"_tags\").Table(\"t\");",
            "ManyToMany<Tag>();",
            "ManyToMany<Tag>(",
            "ManyToMany<Tag>(\"_tags\").Table().Key().ManyToMany();",
            "ManyToMany<Tag>(\"_tags\").Table(\"t\").Key(\"a\", ).ManyToMany(\"b\").Inverse();",
            "ManyToMany<Tag>(\"_tags\").Inverse(",
            "ManyToMany<Tag>(\"_tags\").Cascade().BatchSize().OptimisticLock().Schema().TenantColumn();",
            "ManyToMany<Tag>(\"_tags\").",
            "ManyToMany<Tag[]>(\"_tags\").Table(\"t\").Key(\"a\").ManyToMany(\"b\");",
        };

        foreach (var statement in partial)
        {
            var (run, _) = Run(Mappings(statement, Courses));

            await Assert.That(run.Results[0].Exception).IsNull();
            await Assert.That(Ids(run)).DoesNotContain("CS8785");
        }
    }

    [Test]
    public async Task RunAfterAnUnrelatedEditKeepsManyToManyOutputsCached()
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources(
            Domain,
            Mappings(Tags, Courses)
        );

        var driver = GeneratorHarness.Driver().RunGenerators(compilation);

        var edited = compilation.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(
                "namespace Sample; public sealed class Unrelated { }",
                (CSharpParseOptions)compilation.SyntaxTrees.First().Options
            )
        );

        var run = driver.RunGenerators(edited).GetRunResult();
        var steps = run.Results[0].TrackedSteps;

        foreach (var name in new[] { MappingPipeline.ResolveStep, MappingPipeline.RegistryStep })
        {
            await Assert
                .That(
                    steps[name]
                        .SelectMany(step => step.Outputs)
                        .All(output =>
                            output.Reason
                                is IncrementalStepRunReason.Cached
                                    or IncrementalStepRunReason.Unchanged
                        )
                )
                .IsTrue();
        }
    }

    private static string Composite(string targetTenant) => $$"""
        using System.Collections.Generic;

        namespace Sample;

        public readonly record struct CourseKey(long Tenant, long Code);

        public readonly record struct TagKey({{targetTenant}} Tenant, long Code);

        public sealed class Course
        {
            private CourseKey _id;
            private IList<Tag> _tags;
        }

        public sealed class Tag
        {
            private TagKey _id;
        }
        """;

    private static string CompositeMappings(string keys) => $$"""
        using Torpor.Mapping;

        namespace Sample;

        internal sealed class CourseMapping : ClassMapping<Course>
        {
            public CourseMapping()
            {
                Table("courses");
                ComponentAsId<CourseKey>("_id", key =>
                {
                    key.Property(k => k.Tenant).Column("tenant_id");
                    key.Property(k => k.Code).Column("code");
                });
                ManyToMany<Tag>("_tags").Table("course_tags"){{keys}};
            }
        }

        internal sealed class TagMapping : ClassMapping<Tag>
        {
            public TagMapping()
            {
                Table("tags");
                ComponentAsId<TagKey>("_id", key =>
                {
                    key.Property(k => k.Tenant).Column("tenant_id");
                    key.Property(k => k.Code).Column("code");
                });
            }
        }
        """;

    private static string Mappings(
        string course,
        string tag = "",
        string courseExtra = "",
        string tagExtra = ""
    ) => $$"""
        using System;
        using Torpor.Mapping;

        namespace Sample;

        internal sealed class CourseMapping : ClassMapping<Course>
        {
            public CourseMapping()
            {
                Table("courses");
                Id<long>("_id").Column("id");
                {{courseExtra}}
                {{course}}
            }
        }

        internal sealed class TagMapping : ClassMapping<Tag>
        {
            public TagMapping()
            {
                Table("tags");
                Id<long>("_id").Column("id");
                {{tagExtra}}
                {{tag}}
            }
        }
        """;

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(string mapping) =>
        RunRaw(Domain, mapping);

    private static (GeneratorDriverRunResult Run, Compilation Output) RunRaw(
        params string[] sources
    )
    {
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationWithDomainSources(sources),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static ImmutableArray<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id)];

    private static ImmutableArray<Diagnostic> Errors(
        GeneratorDriverRunResult run,
        Compilation output
    ) =>
        [
            .. run
                .Diagnostics.Concat(output.GetDiagnostics())
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error),
        ];

    private static string Generated(GeneratorDriverRunResult run, string suffix) =>
        run.Results[0]
            .GeneratedSources.Single(source =>
                source.HintName.EndsWith(suffix, StringComparison.Ordinal)
            )
            .SourceText.ToString();
}
