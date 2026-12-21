using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Mapping.Reading;
using Torpor.Mapping;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// A database-generated version (ADR-0016): <c>Version&lt;uint&gt;(…).Column("xmin").Generated(…)</c>
/// and its diagnostics TORP0056 to TORP0058, with the precedence of Decision 6: one diagnostic per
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

    private const string FieldVersion =
        "Version<uint>(\"_rowVersion\").Column(\"xmin\").Generated(VersionGeneration.Always)";

    private const string PropertyVersion =
        "Version(ledger => ledger.Stamp).Column(\"xmin\").Generated(VersionGeneration.Always)";

    [Test]
    [Arguments(FieldVersion)]
    [Arguments(PropertyVersion)]
    public async Task AValidGeneratedVersionIsEmittedWithNoDiagnosticAndCompiles(string declaration)
    {
        var (run, output) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task TheGeneratorConstantsMatchTheRuntimeVersionGeneration()
    {
        var never = VersionGeneration.Never;
        var always = VersionGeneration.Always;

        await Assert.That((int)never).IsEqualTo(TorporNames.GenerationNever);
        await Assert.That((int)always).IsEqualTo(TorporNames.GenerationAlways);
    }

    [Test]
    public async Task TheShapeIsCreatedWithAGeneratedVersion()
    {
        var persistence = PersistenceOf(FieldVersion);

        await Assert.That(persistence).Contains("\"xmin\"");
        await Assert.That(persistence).Contains("versionGenerated: true");
    }

    [Test]
    public async Task TheInsertBindsNoVersion()
    {
        var insert = Between(PersistenceOf(FieldVersion), ".BindInsert(", ".BindUpdate(");

        await Assert.That(insert).DoesNotContain("RowVersion");
        await Assert.That(insert).Contains("Accessors.Name(entity)");
    }

    [Test]
    public async Task TheUpdateBindsTheKeyThenTheCurrentVersionAsAnInt4WithNoNextValue()
    {
        var update = Between(PersistenceOf(FieldVersion), ".BindUpdate(", ".BindVersion(");
        var key = update.IndexOf("Accessors.Id(entity)", System.StringComparison.Ordinal);
        var version = update.IndexOf("(int)Accessors.RowVersion", System.StringComparison.Ordinal);

        await Assert
            .That(update)
            .Contains("sink.Add<int>(unchecked((int)Accessors.RowVersion(entity)));");

        await Assert.That(update).DoesNotContain("sink.Add<uint>");
        await Assert.That(update).DoesNotContain("+ 1");
        await Assert.That(key).IsGreaterThanOrEqualTo(0);
        await Assert.That(key).IsLessThan(version);
    }

    [Test]
    public async Task TheCurrentVersionIsBoundOnlyWhenTheUpdateChecksIt()
    {
        var update = Between(PersistenceOf(FieldVersion), ".BindUpdate(", ".BindVersion(");
        var key = update.IndexOf("Accessors.Id(entity)", System.StringComparison.Ordinal);

        var checkedVersion = update.IndexOf(
            "if (version == global::Torpor.Sql.VersionWrite.Checked)",
            System.StringComparison.Ordinal
        );

        var version = update.IndexOf("(int)Accessors.RowVersion", System.StringComparison.Ordinal);

        await Assert.That(update).Contains("global::Torpor.Sql.VersionWrite version, ");
        await Assert.That(checkedVersion).IsGreaterThan(key);
        await Assert.That(version).IsGreaterThan(checkedVersion);

        await Assert
            .That(update)
            .Contains(
                "if (changes.IsEmpty && version == global::Torpor.Sql.VersionWrite.AlreadyWritten)"
            );
    }

    /// <summary>The row's <c>xmin</c> is read as its stored <c>uint</c> and compared directly (ADR-0020, ADR-0030).</summary>
    [Test]
    public async Task TheVersionColumnOfARowIsComparedAsAUInt()
    {
        var compare = Between(PersistenceOf(FieldVersion), ".MatchesRowVersion<", ".Capture(");

        await Assert.That(compare).Contains("!reader.IsDBNull(");
        await Assert
            .That(compare)
            .Contains("Accessors.RowVersion(entity) == reader.GetFieldValue<uint>(");
        await Assert.That(compare).DoesNotContain("(int)");
        await Assert.That(compare).DoesNotContain("EqualityComparer");
    }

    [Test]
    public async Task TheDeleteBindsTheVersionAsAnInt4()
    {
        var bind = Between(PersistenceOf(FieldVersion), ".BindVersion(", ".AdvanceVersion(");

        await Assert
            .That(bind)
            .Contains("sink.Add<int>(unchecked((int)Accessors.RowVersion(entity)));");
    }

    [Test]
    public async Task AdvanceVersionIsEmptyAndAcceptGeneratedVersionWritesTheMember()
    {
        var persistence = PersistenceOf(FieldVersion);
        var advance = Between(persistence, ".AdvanceVersion(", ".AcceptGeneratedVersion(");
        var accept = Between(persistence, ".AcceptGeneratedVersion(", ".AttachLoaders(");

        await Assert.That(advance).DoesNotContain("++");
        await Assert.That(advance).DoesNotContain("RowVersion");
        await Assert.That(accept).Contains("Accessors.RowVersion(entity) = version;");
    }

    [Test]
    public async Task DirtyCheckingNeverComparesAGeneratedVersion()
    {
        var changes = Between(PersistenceOf(FieldVersion), ".Changes(", ".BindId(");

        await Assert.That(changes).DoesNotContain("RowVersion");
    }

    [Test]
    public async Task TheCriteriaColumnsOfAGeneratedVersionAreNotGenerated()
    {
        var (run, _) = Run(With(FieldVersion));

        var columns = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith(
                    "LedgerMapping.Columns.g.cs",
                    System.StringComparison.Ordinal
                )
            )
            .ToString();

        await Assert.That(columns).DoesNotContain("RowVersion");
        await Assert.That(columns).Contains("TextColumn<global::Shop.Ledger, string> Name");
    }

    [Test]
    public async Task AGeneratedVersionOnAPropertyIsWrittenThroughItsBackingField()
    {
        var persistence = PersistenceOf(PropertyVersion);

        await Assert.That(persistence).Contains("Name = \"<Stamp>k__BackingField\"");
        await Assert.That(persistence).Contains("Accessors.Stamp(entity) = version;");
    }

    [Test]
    [Arguments("Version<int>(\"_counter\").Column(\"xmin\").Generated(VersionGeneration.Always)")]
    [Arguments("Version<uint>(\"_rowVersion\").Generated(VersionGeneration.Always)")]
    [Arguments(
        "Version<uint>(\"_rowVersion\").Column(\"version\").Generated(VersionGeneration.Always)"
    )]
    public async Task ReportsTorp0056ForAGeneratedVersionThatIsNotANonNullableUintOnXmin(
        string declaration
    )
    {
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0056"], CollectionOrdering.Matching);
        await Assert.That(Message(run)).DoesNotContain("not implemented yet");
    }

    [Test]
    [Arguments("Field<uint>(\"_x\").Column(\"xmin\")")]
    [Arguments("Property(ledger => ledger.Stamp).Column(\"ctid\")")]
    [Arguments("Field<Guid>(\"_owner\").Column(\"tableoid\")")]
    [Arguments("Field<uint>(\"_x\").Column(\"xmax\")")]
    public async Task ReportsTorp0057ForAnyMemberOnASystemColumn(string declaration)
    {
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0057"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ReportsTorp0057ForAnIdOnXmin()
    {
        var (run, _) = Run(WithIdOn("xmin"));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0057"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ReportsTorp0057ForACounterVersionOnXmin()
    {
        var (run, _) = Run(With("Version<int>(\"_counter\").Column(\"xmin\")"));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0057"], CollectionOrdering.Matching);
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

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0038"], CollectionOrdering.Matching);
        await Assert.That(Message(run)).Contains("Generated(VersionGeneration.Always)");
    }

    [Test]
    public async Task AGeneratedNeverCounterIsAnOrdinaryCounter()
    {
        var (run, _) = Run(With("Version<int>(\"_counter\").Generated(VersionGeneration.Never)"));

        await Assert.That(Ids(run)).IsEmpty();
    }

    [Test]
    public async Task ReportsOnlyTorp0056ForAnIntGeneratedOnXmin()
    {
        var (run, _) = Run(
            With("Version<int>(\"_counter\").Column(\"xmin\").Generated(VersionGeneration.Always)")
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0056"], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments("Version<uint>(\"_rowVersion\").Column(\"xmin\").Generated((VersionGeneration)7)")]
    [Arguments("Version<uint>(\"_rowVersion\").Column(\"xmin\").Generated(Pick())")]
    public async Task ReportsOnlyTorp0058ForAGenerationThatIsNotAKnownConstant(string declaration)
    {
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0058"], CollectionOrdering.Matching);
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

    private static string PersistenceOf(string declaration)
    {
        var (run, _) = Run(With(declaration));

        return run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("LedgerMapping.g.cs", System.StringComparison.Ordinal)
            )
            .ToString();
    }

    private static string Between(string source, string start, string end)
    {
        var from = source.IndexOf(start, System.StringComparison.Ordinal);
        var to = source.IndexOf(end, from + start.Length, System.StringComparison.Ordinal);

        return source[from..to];
    }

    private static List<string> Problems(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];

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
