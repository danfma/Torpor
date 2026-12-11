using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

public sealed class CompositeIdentifierTests
{
    private const string Domain = """
        #nullable enable
        namespace Keys;
        public readonly record struct TenantId(System.Guid Value);
        public readonly record struct GroupKey(TenantId TenantId, string Code);
        public sealed class Group
        {
            private GroupKey _id;
            private string _name = "";
            private int _version;
            private uint _xmin;
            private Group() { }
            public GroupKey Id { get; private set; }
        }
        """;

    private const string Leaves = """
        key.Property(k => k.TenantId).Column("tenant_id").ConvertedBy<TenantConverter, System.Guid>();
        key.Property(k => k.Code).Column("code");
        """;

    [Test]
    [Arguments("ComponentAsId<GroupKey>(\"_id\", key =>", "")]
    [Arguments("ComponentAsId(x => x.Id, key =>", "")]
    [Arguments("ComponentAsId<GroupKey>(\"_id\", key =>", "Version<int>(\"_version\");")]
    [Arguments(
        "ComponentAsId<GroupKey>(\"_id\", key =>",
        "Version<uint>(\"_xmin\").Column(\"xmin\").Generated(VersionGeneration.Always);"
    )]
    public async Task EmitsWholeKeyReadingAndUnrolledBinding(string declaration, string version)
    {
        var (run, output) = Run(Domain, Mapping($"{declaration} {{ {Leaves} }});", version));

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert
            .That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty();

        var source = run
            .Results.Single()
            .GeneratedSources.Single(s =>
                s.HintName.EndsWith("GroupMapping.g.cs", StringComparison.Ordinal)
            )
            .SourceText.ToString();

        await Assert.That(source).Contains("new string[] { \"tenant_id\", \"code\" }");
        await Assert.That(source).Contains("Accessors.IdTenantId(ref id)");
        await Assert.That(source).Contains("Accessors.IdCode(ref id)");
        await Assert.That(source).Contains("return id;");
        await Assert.That(source).Contains("columns[1]");
        await Assert.That(source).Contains("columns[2]");
        await Assert.That(source).Contains("Accessors.Id(entity) = id;");
        await Assert.That(source).DoesNotContain("case 1:");
        await Assert.That(source).DoesNotContain("case 2:");
        await Assert.That(source).Contains("sink.Add<global::System.Guid>");
        await Assert.That(source).Contains("sink.Add<string>");
    }

    [Test]
    [Arguments("public record struct GroupKey(TenantId TenantId, string Code);", "TORP0102")]
    [Arguments(
        "public readonly record struct GroupKey(TenantId TenantId, string? Code);",
        "TORP0103"
    )]
    public async Task RefusesUnstableOrNullableKeys(string key, string diagnostic)
    {
        var domain = Domain.Replace(
            "public readonly record struct GroupKey(TenantId TenantId, string Code);",
            key
        );
        var (run, _) = Run(
            domain,
            Mapping($"ComponentAsId<GroupKey>(\"_id\", key => {{ {Leaves} }});")
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains(diagnostic);
        await Assert.That(run.Results.Single().GeneratedSources).IsEmpty();
    }

    [Test]
    [Arguments("key.Property(k => k.TenantId).Column(\"tenant_id\");", "TORP0016")]
    [Arguments(
        "key.Property(k => k.Code).Column(\"code\"); key.Property(k => k.Code).Column(\"code\");",
        "TORP0006"
    )]
    [Arguments("key.Property(k => k.);", "TORP0003")]
    public async Task RefusesIncompleteDuplicateOrHalfTypedLeavesWithoutThrowing(
        string leaves,
        string diagnostic
    )
    {
        var (run, _) = Run(
            Domain,
            Mapping($"ComponentAsId<GroupKey>(\"_id\", key => {{ {leaves} }});")
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains(diagnostic);
        await Assert.That(run.Results.Single().GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task RefusesScalarAndComponentIdentitiesTogether()
    {
        var (run, _) = Run(
            Domain,
            Mapping(
                $"Id<GroupKey>(\"_id\"); ComponentAsId<GroupKey>(\"_id\", key => {{ {Leaves} }});"
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0004");
        await Assert.That(run.Results.Single().GeneratedSources).IsEmpty();
    }

    [Test]
    public async Task GeneratesAWholeKeyCriterionOnlyForACompositeIdentifier()
    {
        var domain =
            Domain + " public sealed class Other { public System.Guid Id { get; private set; } }";

        var mapping =
            Mapping($"ComponentAsId<GroupKey>(\"_id\", key => {{ {Leaves} }});")
            + """

                public sealed class OtherMapping : ClassMapping<Other>
                {
                    public OtherMapping()
                    {
                        Table("others");
                        Id<System.Guid>("<Id>k__BackingField");
                    }
                }
                """;

        var (run, output) = Run(domain, mapping);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert
            .That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty();

        var sources = run.Results.Single().GeneratedSources;

        string Columns(string mappingName) =>
            sources
                .Single(s =>
                    s.HintName.EndsWith(mappingName + ".Columns.g.cs", StringComparison.Ordinal)
                )
                .SourceText.ToString();

        await Assert.That(Columns("GroupMapping")).Contains("IdEq(global::Keys.GroupKey id)");
        await Assert.That(Columns("GroupMapping")).Contains("IdentifierCriteria.Eq<");
        await Assert.That(Columns("OtherMapping")).DoesNotContain("IdEq");
    }

    [Test]
    public async Task RefusedKeyLeavesUnrelatedGeneratedOutputCompilable()
    {
        var domain =
            Domain.Replace(
                "public readonly record struct GroupKey(TenantId TenantId, string Code);",
                "public record struct GroupKey(TenantId TenantId, string Code);",
                StringComparison.Ordinal
            ) + " public sealed class Other { public System.Guid Id { get; private set; } }";

        var mapping =
            Mapping($"ComponentAsId<GroupKey>(\"_id\", key => {{ {Leaves} }});")
            + """

                public sealed class OtherMapping : ClassMapping<Other>
                {
                    public OtherMapping()
                    {
                        Table("others");
                        Id<System.Guid>("<Id>k__BackingField");
                    }
                }
                """;

        var (run, output) = Run(domain, mapping);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0102");
        await Assert
            .That(
                run.Results.Single()
                    .GeneratedSources.Any(s =>
                        s.HintName.EndsWith("OtherMapping.g.cs", StringComparison.Ordinal)
                    )
            )
            .IsTrue();
        await Assert
            .That(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error))
            .IsEmpty();
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(
        string domain,
        string mapping
    )
    {
        var reference = GeneratorHarness.CompileReferenceAssembly(domain, withLazyRef: false);
        var compilation = GeneratorHarness.CompilationAgainst(reference, mapping);
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return (driver.GetRunResult(), output);
    }

    private static string Mapping(string identity, string version = "") => $$"""
        #nullable enable
        using Torpor.Mapping;
        using Torpor.Conversion;
        using Keys;
        namespace Mappings;
        public sealed class TenantConverter : IValueConverter<TenantId, System.Guid>
        {
            public static System.Guid ToProvider(TenantId value) => value.Value;
            public static TenantId FromProvider(System.Guid value) => new(value);
        }
        public sealed class GroupMapping : ClassMapping<Group>
        {
            public GroupMapping()
            {
                Schema("academic");
                Table("groups");
                Field<string>("_name");
                {{identity}}
                {{version}}
            }
        }
        """;
}
