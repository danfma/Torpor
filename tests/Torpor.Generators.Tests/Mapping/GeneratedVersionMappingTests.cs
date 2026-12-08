using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// A database-generated version (ADR-0015): <c>Version&lt;uint&gt;(…).Column("xmin").Generated(…)</c>
/// and its diagnostics TORP0045 to TORP0047, with the precedence of Decision 6: one diagnostic per
/// <c>Version</c> call.
/// </summary>
public sealed class GeneratedVersionMappingTests
{
    private const string Domain = """
        using System;

        namespace Shop;

        public sealed class Ledger
        {
            private Guid _id;
            private uint _rowVersion;
            private int _counter;
            private string _name = "";
            private uint _x;
            private Guid _owner;

            public uint Stamp { get; private set; }
        }
        """;

    [Test]
    [Arguments(
        "Version<uint>(\"_rowVersion\").Column(\"xmin\").Generated(VersionGeneration.Always)"
    )]
    [Arguments(
        "Version(ledger => ledger.Stamp).Column(\"xmin\").Generated(VersionGeneration.Always)"
    )]
    public async Task AValidGeneratedVersionOnlyReportsThatItIsNotImplementedYet(string declaration)
    {
        var (run, _) = Run(With(declaration));

        // Slice 2 of ADR-0015: the DSL and the diagnostics land before the emission, so a valid
        // generated version is still refused, through TORP0045.
        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0045"]);
        await Assert.That(Message(run)).Contains("not implemented yet");
    }

    [Test]
    [Arguments("Version<int>(\"_counter\").Column(\"xmin\").Generated(VersionGeneration.Always)")]
    [Arguments("Version<uint>(\"_rowVersion\").Generated(VersionGeneration.Always)")]
    [Arguments(
        "Version<uint>(\"_rowVersion\").Column(\"version\").Generated(VersionGeneration.Always)"
    )]
    public async Task ReportsTorp0045ForAGeneratedVersionThatIsNotANonNullableUintOnXmin(
        string declaration
    )
    {
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0045"]);
        await Assert.That(Message(run)).DoesNotContain("not implemented yet");
    }

    [Test]
    [Arguments("Field<uint>(\"_x\").Column(\"xmin\")")]
    [Arguments("Property(ledger => ledger.Stamp).Column(\"ctid\")")]
    [Arguments("Field<Guid>(\"_owner\").Column(\"tableoid\")")]
    [Arguments("Field<uint>(\"_x\").Column(\"xmax\")")]
    public async Task ReportsTorp0046ForAnyMemberOnASystemColumn(string declaration)
    {
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0046"]);
    }

    [Test]
    public async Task ReportsTorp0046ForAnIdOnXmin()
    {
        var (run, _) = Run(WithIdOn("xmin"));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0046"]);
    }

    [Test]
    public async Task ReportsTorp0046ForACounterVersionOnXmin()
    {
        var (run, _) = Run(With("Version<int>(\"_counter\").Column(\"xmin\")"));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0046"]);
    }

    [Test]
    public async Task ReportsNoSystemColumnForTheSameNameInAnotherCase()
    {
        var (run, _) = Run(With("Field<uint>(\"_x\").Column(\"XMIN\")"));

        await Assert.That(Ids(run)).IsEmpty();
    }

    [Test]
    [Arguments("Version<uint>(\"_rowVersion\").Column(\"xmin\")")]
    [Arguments("Version<uint>(\"_rowVersion\")")]
    [Arguments(
        "Version<uint>(\"_rowVersion\").Column(\"xmin\").Generated(VersionGeneration.Never)"
    )]
    public async Task ReportsOnlyTorp0038ForACounterThatIsAUint(string declaration)
    {
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0038"]);
        await Assert.That(Message(run)).Contains("Generated(VersionGeneration.Always)");
    }

    [Test]
    public async Task AGeneratedNeverCounterIsAnOrdinaryCounter()
    {
        var (run, _) = Run(With("Version<int>(\"_counter\").Generated(VersionGeneration.Never)"));

        await Assert.That(Ids(run)).IsEmpty();
    }

    [Test]
    public async Task ReportsOnlyTorp0045ForAnIntGeneratedOnXmin()
    {
        var (run, _) = Run(
            With("Version<int>(\"_counter\").Column(\"xmin\").Generated(VersionGeneration.Always)")
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0045"]);
    }

    [Test]
    [Arguments("Version<uint>(\"_rowVersion\").Column(\"xmin\").Generated((VersionGeneration)7)")]
    [Arguments("Version<uint>(\"_rowVersion\").Column(\"xmin\").Generated(Pick())")]
    public async Task ReportsOnlyTorp0047ForAGenerationThatIsNotAKnownConstant(string declaration)
    {
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0047"]);
    }

    [Test]
    public async Task ReportsTorp0013ForGeneratedCalledTwice()
    {
        var (run, _) = Run(
            With(
                "Version<uint>(\"_rowVersion\").Column(\"xmin\").Generated(VersionGeneration.Always).Generated(VersionGeneration.Always)"
            )
        );

        await Assert.That(Ids(run)).Contains("TORP0013");
        await Assert.That(Ids(run)).DoesNotContain("TORP0001");
    }

    private static string With(string declaration) => $$"""
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class LedgerMapping : ClassMapping<Ledger>
        {
            public LedgerMapping()
            {
                Table("ledgers");
                Id<Guid>("_id");
                Field<string>("_name");
                {{declaration}};
            }

            private static VersionGeneration Pick() => VersionGeneration.Always;
        }
        """;

    private static string WithIdOn(string column) => $$"""
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class LedgerMapping : ClassMapping<Ledger>
        {
            public LedgerMapping()
            {
                Table("ledgers");
                Id<Guid>("_id").Column("{{column}}");
                Field<string>("_name");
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

    private static List<string> Ids(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id).OrderBy(id => id)];

    private static string Message(GeneratorDriverRunResult run) =>
        string.Join(
            "\n",
            run.Diagnostics.Select(diagnostic =>
                diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture)
            )
        );
}
