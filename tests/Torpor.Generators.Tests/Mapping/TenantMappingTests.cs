using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

public sealed class TenantMappingTests
{
    private const string Domain = """
        using System;
        namespace Shop;
        public sealed class Ledger
        {
            private Guid _id;
            private Guid _tenant;
            private Guid _otherTenant;
            private string _name = "";
            public Guid Organization { get; private set; }
        }
        public readonly record struct OrganizationId(Guid Value);
        public sealed record OrganizationKey(Guid Value);
        public sealed class UnequalOrganization { }
        """;

    [Test]
    [Arguments("TenantId<Guid>(\"_tenant\");", "tenant_id")]
    [Arguments(
        "TenantId(ledger => ledger.Organization).Column(\"organization_id\");",
        "organization_id"
    )]
    public async Task TenantMetadataCompilesWithCanonicalGuid(string declaration, string column)
    {
        var (run, output) = Run(declaration);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert
            .That(
                output
                    .GetDiagnostics()
                    .Where(problem => problem.Severity == DiagnosticSeverity.Error)
            )
            .IsEmpty();

        var persistence = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("LedgerMapping.g.cs", StringComparison.Ordinal)
            )
            .ToString();

        await Assert.That(persistence).Contains($"null, \"{column}\", typeof(global::System.Guid)");
        await Assert.That(persistence).Contains(".EnsureTenant(");
        await Assert.That(persistence).Contains(".FillTenant(");
        await Assert.That(persistence).Contains("TenantMismatchException");
    }

    [Test]
    [Arguments("TenantId<int>(\"_tenant\");")]
    [Arguments("TenantId<Guid?>(\"_tenant\");")]
    [Arguments("TenantId<string>(\"_tenant\");")]
    public async Task InvalidTenantTypesHaveDedicatedDiagnostic(string declaration)
    {
        var (run, _) = Run(declaration);

        await Assert.That(run.Diagnostics.Select(problem => problem.Id)).Contains("TORP0041");

        await Assert
            .That(
                run.Diagnostics.Single(problem => problem.Id == "TORP0041")
                    .GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
            .DoesNotContain("immutable");
    }

    [Test]
    public async Task RefusedTenantMemberReportsOnlyItsOwnDiagnostic()
    {
        // "_toString" names the accessor ToString, which generated code reserves: the member is
        // refused before it has a column, so nothing can be said about its tenant type.
        var (run, _) = Run("TenantId<Guid>(\"_toString\");");

        await Assert
            .That(run.Diagnostics.Select(problem => problem.Id))
            .IsEquivalentTo(["TORP0014"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task MultipleTenantDeclarationsHaveDedicatedDiagnostic()
    {
        var (run, _) = Run(
            "TenantId<Guid>(\"_tenant\"); TenantId<Guid>(\"_otherTenant\").Column(\"other\");"
        );

        await Assert.That(run.Diagnostics.Select(problem => problem.Id)).Contains("TORP0042");
    }

    [Test]
    [Arguments("OrganizationId")]
    [Arguments("OrganizationKey")]
    public async Task ValueObjectTenantUsesColumnLocalConverter(string type)
    {
        var converter = $$"""
            public sealed class OrganizationConverter : Torpor.Conversion.IValueConverter<{{type}}, Guid>
            {
                public static Guid ToProvider({{type}} value) => value.Value;
                public static {{type}} FromProvider(Guid value) => new(value);
            }
            """;

        var (run, output) = Run(
            $"TenantId<{type}>(\"_tenant\").ConvertedBy<OrganizationConverter, Guid>();",
            converter
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert
            .That(
                output
                    .GetDiagnostics()
                    .Where(problem => problem.Severity == DiagnosticSeverity.Error)
            )
            .IsEmpty();

        var persistence = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("LedgerMapping.g.cs", StringComparison.Ordinal)
            )
            .ToString();

        await Assert
            .That(persistence)
            .Contains(
                $"__FromProvider<global::Shop.Persistence.OrganizationConverter, global::Shop.{type}, global::System.Guid>(tenant)"
            );

        // An unset tenant is accepted only where the assignment says so, and only if the value a
        // fill would assign reads back as the session's tenant; the check itself assigns nothing,
        // and the converter is otherwise reached only by a tenant that is set.
        await Assert
            .That(persistence)
            .Contains(
                "if ((assignment & global::Torpor.Sessions.TenantAssignment.AcceptUnset) == 0)"
            );

        await Assert
            .That(persistence)
            .Contains(
                $".Default.Equals(filled, default!) || __ToProvider<global::Shop.Persistence.OrganizationConverter, global::Shop.{type}, global::System.Guid>(filled) != tenant)"
            );

        await Assert
            .That(persistence)
            .Contains(
                $"else if (__ToProvider<global::Shop.Persistence.OrganizationConverter, global::Shop.{type}, global::System.Guid>("
            );
    }

    [Test]
    public async Task NonEquatableTenantHasDedicatedDiagnostic()
    {
        var converter = """
            public sealed class OrganizationConverter : Torpor.Conversion.IValueConverter<UnequalOrganization, Guid>
            {
                public static Guid ToProvider(UnequalOrganization value) => Guid.NewGuid();
                public static UnequalOrganization FromProvider(Guid value) => new();
            }
            """;

        var (run, _) = Run(
            "TenantId<UnequalOrganization>(\"_tenant\").ConvertedBy<OrganizationConverter, Guid>();",
            converter
        );

        await Assert.That(run.Diagnostics.Select(problem => problem.Id)).Contains("TORP0041");
    }

    [Test]
    public async Task GlobalToTenantReferenceHasDedicatedDiagnostic()
    {
        var domain = """
            using System;
            using Shop.Kernel;
            namespace Shop;
            public sealed class Owner { private Guid _id; private Reference<Child, Guid> _child; }
            public sealed class Child { private Guid _id; private Guid _tenant; }
            """;

        var mapping = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class OwnerMapping : ClassMapping<Owner>
            {
                public OwnerMapping() { Table("owners"); Id<Guid>("_id"); ManyToOne<Child, Guid>("_child"); }
            }
            public sealed class ChildMapping : ClassMapping<Child>
            {
                public ChildMapping() { Table("children"); Id<Guid>("_id"); TenantId<Guid>("_tenant"); }
            }
            """;

        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(domain),
            mapping
        );
        var driver = GeneratorHarness.Driver().RunGenerators(compilation);

        await Assert
            .That(driver.GetRunResult().Diagnostics.Select(problem => problem.Id))
            .Contains("TORP0043");
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(
        string declaration,
        string converter = ""
    )
    {
        var mapping = $$"""
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            {{converter}}
            public sealed class LedgerMapping : ClassMapping<Ledger>
            {
                public LedgerMapping()
                {
                    Table("ledgers");
                    Id<Guid>("_id");
                    {{declaration}}
                    Field<string>("_name");
                }
            }
            """;

        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(Domain),
            mapping
        );
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return (driver.GetRunResult(), output);
    }
}
