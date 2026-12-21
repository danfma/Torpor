using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// References and key-owning collections to a composite identifier (ADR-0026, Decisions 3 and 4):
/// ordered foreign key columns, columns shared with the entity's own members, and the diagnostics
/// TORP0112 to TORP0115.
/// </summary>
public sealed class CompositeAssociationTests
{
    private const string Domain = """
        using System;
        using System.Collections.Generic;
        using Shop.Kernel;

        namespace Shop;

        public readonly record struct SectionKey(Guid TenantId, Guid Id);
        public readonly record struct SeatKey(Guid TenantId, Guid Id);

        public sealed class Section
        {
            private SectionKey _id;
            private IList<Berth> _berths = new List<Berth>();
        }

        public sealed class Seat
        {
            private SeatKey _id;
            private int _zone;
            private Reference<Section, SectionKey> _section;
            private Reference<Section, SectionKey> _other;
            private SectionKey? _sectionKey;
        }

        public sealed class Berth
        {
            private SeatKey _id;
            private string _label = "";
        }
        """;

    private const string Leaves = """
        key.Property(k => k.TenantId).Column("tenant_id");
        key.Property(k => k.Id).Column("id");
        """;

    [Test]
    public async Task ASharedTenantColumnIsReadByTheReferenceAndWrittenByTheKeyOnly()
    {
        var (run, output) = Run(
            SeatMapping(
                "ManyToOne<Section, SectionKey>(\"_section\").Columns(\"tenant_id\", \"section_id\");"
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        var source = Generated(run, "SeatMapping");

        await Assert
            .That(source)
            .Contains("new string[] { \"tenant_id\", \"id\", \"section_id\" }");
        await Assert.That(source).DoesNotContain("\"tenant_id\", \"id\", \"tenant_id\"");
        await Assert
            .That(source)
            .Contains(
                "ManyToOneEdge.Reference(typeof(global::Shop.Section), global::Torpor.Sql.KeyColumns.Of(\"tenant_id\", \"section_id\"), "
            );
        await Assert.That(source).Contains("SectionIdWritten(entity)");
        await Assert.That(source).Contains("var key = SectionWrittenKey(entity);");
        await Assert.That(source).Contains("its column 'tenant_id' is written by");
        await Assert.That(source).DoesNotContain("SectionTenantIdWritten(entity)");
    }

    [Test]
    public async Task AKeyOnlyCompositeMemberIsTheKeyAndItsEdgeIsKeyOnly()
    {
        var (run, output) = Run(
            SeatMapping(
                "ManyToOne<Section?, SectionKey>(\"_sectionKey\").KeyOnly().Columns(\"tenant_id\", \"section_id\");"
            )
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        var source = Generated(run, "SeatMapping");

        await Assert
            .That(source)
            .Contains(
                "ManyToOneEdge.KeyOnly(typeof(global::Shop.Section), global::Torpor.Sql.KeyColumns.Of(\"tenant_id\", \"section_id\"))"
            );
        await Assert.That(source).Contains("are NULL and some are not");
    }

    [Test]
    public async Task ANullableCompositeReferenceIsAbsentOnlyWhenEveryOwnColumnIsNull()
    {
        var (run, output) = Run(
            SeatMapping(
                "ManyToOne<Section?, SectionKey>(\"_section\").Columns(\"tenant_id\", \"section_id\");"
            )
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(Generated(run, "SeatMapping")).Contains("are NULL and some are not");
    }

    [Test]
    public async Task VerifyDescribesACompositeReferenceByItsOwnFieldRatherThanATargetKeyLeaf()
    {
        var (run, output) = Run(
            SeatMapping(
                """
                ManyToOne<Section, SectionKey>("_section").Columns("tenant_id", "section_id");
                ManyToOne<Section?, SectionKey>("_other").Columns("other_tenant_id", "other_section_id");
                """
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        var source = Generated(run, "SeatMapping");

        await Assert
            .That(source)
            .Contains("ProbeField(problems, \"field _section (Shop.Section)\"");

        await Assert.That(source).Contains("ProbeField(problems, \"field _other (Shop.Section?)\"");

        await Assert.That(source).Contains("a key leaf of field _section (Shop.Section)");
        await Assert.That(source).Contains("a key leaf of field _other (Shop.Section?)");
        await Assert
            .That(source)
            .DoesNotContain("ProbeField(problems, \"auto-property TenantId (System.Guid)\",");

        await Assert
            .That(source)
            .DoesNotContain("ProbeField(problems, \"auto-property Id (System.Guid)\",");
    }

    [Test]
    [Arguments("\"section_id\"", "TORP0112")]
    [Arguments("\"tenant_id\", \"section_id\", \"extra\"", "TORP0112")]
    [Arguments("\"section_id\", \"section_id\"", "TORP0113")]
    [Arguments("\"\", \"section_id\"", "TORP0113")]
    [Arguments("Name(), \"section_id\"", "TORP0113")]
    [Arguments("", "TORP0113")]
    [Arguments("\"tenant_id\", \"id\"", "TORP0115")]
    public async Task RefusesAMalformedColumnListWithoutThrowing(string columns, string diagnostic)
    {
        var (run, _) = Run(
            SeatMapping($"ManyToOne<Section, SectionKey>(\"_section\").Columns({columns});")
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert
            .That(
                string.Join(
                    ",",
                    run.Diagnostics.Select(d =>
                        d.Id + d.GetMessage(System.Globalization.CultureInfo.InvariantCulture)
                    )
                )
            )
            .Contains(diagnostic);
        await Assert.That(HasGenerated(run, "SeatMapping")).IsFalse();
    }

    [Test]
    [Arguments(".Column(\"section_id\").Columns(\"tenant_id\", \"section_id\")")]
    [Arguments(".Columns(\"tenant_id\", \"section_id\").Column(\"section_id\")")]
    public async Task ColumnAndColumnsTogetherAreTorp0116(string modifiers)
    {
        var (run, _) = Run(
            SeatMapping($"ManyToOne<Section, SectionKey>(\"_section\"){modifiers};")
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0116");
        await Assert.That(HasGenerated(run, "SeatMapping")).IsFalse();
    }

    [Test]
    public async Task ASharedColumnOfAPlainFieldIsTorp0117()
    {
        var mapping = SeatMapping(
            "ManyToOne<Section, SectionKey>(\"_section\").Columns(\"tenant_zone\", \"section_id\");",
            "Field<int>(\"_zone\").Column(\"tenant_zone\");"
        );

        var (run, _) = Run(mapping);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0117");
        await Assert.That(HasGenerated(run, "SeatMapping")).IsFalse();
    }

    [Test]
    public async Task AColumnTwoReferencesNameWithoutAnOtherOwnerIsStillADuplicate()
    {
        var (run, _) = Run(
            SeatMapping(
                "ManyToOne<Section, SectionKey>(\"_section\").Columns(\"zone_tenant\", \"section_id\");"
                    + "ManyToOne<Section, SectionKey>(\"_other\").Columns(\"zone_tenant\", \"other_id\");"
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0006");
    }

    [Test]
    public async Task AHalfTypedColumnListNeverThrows()
    {
        var (run, _) = Run(
            SeatMapping("ManyToOne<Section, SectionKey>(\"_section\").Columns(\"tenant_id\", ")
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
    }

    [Test]
    public async Task AKeyOwningCollectionSharesTheColumnsTheChildMapsItself()
    {
        var (run, output) = Run(
            SectionMapping(".Key(\"tenant_id\", \"section_id\")"),
            BerthMapping
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
        await Assert
            .That(Generated(run, "SectionMapping"))
            .Contains(
                "OneToManyEdge(typeof(global::Shop.Berth), global::Torpor.Sql.KeyColumns.Of(\"tenant_id\", \"section_id\"), (global::Torpor.Mapping.Cascade)7"
            );
    }

    [Test]
    [Arguments(".Key(\"section_id\")", "TORP0112")]
    [Arguments(".Key(\"tenant_id\", \"id\")", "TORP0115")]
    [Arguments(".Key(\"tenant_id\", \"\")", "TORP0113")]
    [Arguments(".Key(\"TENANT_ID\", \"section_id\")", "TORP0026")]
    public async Task RefusesAKeyOwningColumnListThatDoesNotFit(string key, string diagnostic)
    {
        var (run, _) = Run(SectionMapping(key), BerthMapping);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains(diagnostic);
    }

    [Test]
    public async Task ColumnDefinitionsDescribeACompositeIdAndAReferenceSharingAKeyLeaf()
    {
        var (run, output) = Run(
            SeatMapping(
                "ManyToOne<Section?, SectionKey>(\"_section\").Columns(\"tenant_id\", \"section_id\");",
                "Field<int>(\"_zone\");"
            )
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        // Schema validation (ADR-0029): one definition per shape column; the shared leaf
        // tenant_id is the key's, and section_id takes the type of its target's key leaf.
        await Assert
            .That(Definitions(Generated(run, "SeatMapping")))
            .IsEqualTo(
                "(\"tenant_id\", typeof(global::System.Guid), false)|"
                    + "(\"id\", typeof(global::System.Guid), false)|"
                    + "(\"zone\", typeof(int), false)|"
                    + "(\"section_id\", typeof(global::System.Guid), true)"
            );
    }

    [Test]
    public async Task ColumnDefinitionsOfAKeyOwningChildListOnlyItsOwnColumns()
    {
        var (run, _) = Run(SectionMapping(".Key(\"tenant_id\", \"section_id\")"), BerthMapping);

        // The owner key (section_id) is no column of the child's shape: the catalog adds it,
        // paired by position with the owner's key leaves (ADR-0029).
        await Assert
            .That(Definitions(Generated(run, "BerthMapping")))
            .IsEqualTo(
                "(\"tenant_id\", typeof(global::System.Guid), false)|"
                    + "(\"id\", typeof(global::System.Guid), false)|"
                    + "(\"label\", typeof(string), false)"
            );
    }

    private static string Definitions(string source)
    {
        const string prefix = "new global::Torpor.Sql.ColumnDefinition(";

        return string.Join(
            "|",
            source
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.StartsWith(prefix, System.StringComparison.Ordinal))
                .Select(line => "(" + line[prefix.Length..].TrimEnd(','))
        );
    }

    private static bool HasGenerated(GeneratorDriverRunResult run, string mapping) =>
        run
            .Results.Single()
            .GeneratedSources.Any(source =>
                source.HintName.EndsWith(mapping + ".g.cs", System.StringComparison.Ordinal)
            );

    private static string Generated(GeneratorDriverRunResult run, string mapping) =>
        run
            .Results.Single()
            .GeneratedSources.Single(source =>
                source.HintName.EndsWith(mapping + ".g.cs", System.StringComparison.Ordinal)
            )
            .SourceText.ToString();

    private static string SeatMapping(string associations, string extra = "") => $$"""
        #nullable enable
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class SectionMapping : ClassMapping<Section>
        {
            public SectionMapping()
            {
                Table("sections");
                ComponentAsId<SectionKey>("_id", key => { {{Leaves}} });
            }
        }

        public sealed class SeatMapping : ClassMapping<Seat>
        {
            public static string Name() => "x";

            public SeatMapping()
            {
                Table("seats");
                ComponentAsId<SeatKey>("_id", key => { {{Leaves}} });
                {{extra}}
                {{associations}}
            }
        }
        """;

    private static string SectionMapping(string key) => $$"""
        #nullable enable
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class SectionMapping : ClassMapping<Section>
        {
            public SectionMapping()
            {
                Table("sections");
                ComponentAsId<SectionKey>("_id", key => { {{Leaves}} });
                OneToMany<Berth>("_berths"){{key}}.Cascade(Cascade.All | Cascade.DeleteOrphans);
            }
        }
        """;

    private const string BerthMapping = """
        #nullable enable
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class BerthMapping : ClassMapping<Berth>
        {
            public BerthMapping()
            {
                Table("berths");
                ComponentAsId<SeatKey>("_id", key =>
                {
                    key.Property(k => k.TenantId).Column("tenant_id");
                    key.Property(k => k.Id).Column("id");
                });
                Field<string>("_label");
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

    private static List<string> Problems(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];
}
