using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// <c>Version</c> (ADR-0010): the version column in the shape, its exclusion from dirty checking, its
/// binding and increment, and the diagnostics TORP0038 and TORP0039.
/// </summary>
public sealed class VersionMappingTests
{
    private const string Domain = """
        using System;

        namespace Shop;

        public sealed class Ledger
        {
            private Guid _id;
            private int _version;
            private string _name = "";
        }

        public sealed class Journal
        {
            private Guid _id;
            private string _title = "";

            public long Revision { get; private set; }
        }

        public sealed class Plain
        {
            private Guid _id;
            private string _name = "";
        }
        """;

    private const string Mappings = """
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
                Version<int>("_version");
            }
        }

        public sealed class JournalMapping : ClassMapping<Journal>
        {
            public JournalMapping()
            {
                Table("journals");
                Id<Guid>("_id");
                Version(journal => journal.Revision).Column("rev");
                Field<string>("_title");
            }
        }

        public sealed class PlainMapping : ClassMapping<Plain>
        {
            public PlainMapping()
            {
                Table("plains");
                Id<Guid>("_id");
                Field<string>("_name");
            }
        }
        """;

    [Test]
    public async Task GeneratesCodeThatCompilesWithoutDiagnostics()
    {
        var (run, output) = Run(Mappings);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task TheShapeNamesTheVersionColumn()
    {
        var ledger = Persistence(Mappings, "LedgerMapping");
        var journal = Persistence(Mappings, "JournalMapping");

        await Assert.That(ledger).Contains("new string[] { \"id\" }, \"version\");");
        await Assert.That(journal).Contains("new string[] { \"id\" }, \"rev\");");
    }

    [Test]
    public async Task VersionedMappingsExposeTypedCriteriaColumnsWithoutChangingTheVersionShape()
    {
        var ledger = Persistence(Mappings, "LedgerMapping");
        var journal = Persistence(Mappings, "JournalMapping");
        var (run, output) = Run(Mappings);

        var ledgerColumns = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith(
                    "LedgerMapping.Columns.g.cs",
                    System.StringComparison.Ordinal
                )
            )
            .ToString();

        var journalColumns = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith(
                    "JournalMapping.Columns.g.cs",
                    System.StringComparison.Ordinal
                )
            )
            .ToString();

        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(ledger).Contains("CriteriaShape => CachedShape;");
        await Assert.That(ledger).Contains("new string[] { \"id\" }, \"version\");");
        await Assert.That(ledgerColumns).Contains("Column<global::Shop.Ledger, int> Version");
        await Assert.That(ledgerColumns).Contains(".Generated(LedgerPersistence.CriteriaShape, 2,");
        await Assert.That(ledgerColumns).Contains("TextColumn<global::Shop.Ledger, string> Name");
        await Assert.That(journal).Contains("new string[] { \"id\" }, \"rev\");");
        await Assert.That(journalColumns).Contains("Column<global::Shop.Journal, long> Revision");

        await Assert
            .That(journalColumns)
            .Contains(".Generated(JournalPersistence.CriteriaShape, 1,");

        await Assert
            .That(journalColumns)
            .Contains("TextColumn<global::Shop.Journal, string> Title");
    }

    /// <summary>ADR-0023, Amendment 2: a version refresh reads the version column alone, and a full one writes every member but the key.</summary>
    [Test]
    public async Task APersistenceRefreshesTheVersionAloneOrEveryMemberButTheKey()
    {
        var ledger = Persistence(Mappings, "LedgerMapping");
        var plain = Persistence(Mappings, "PlainMapping");

        var full = BodyOf(ledger, ".Refresh<TColumns>(");
        var version = BodyOf(ledger, ".RefreshVersion<TColumns>(");

        await Assert.That(full).DoesNotContain("Accessors.Id(entity)");
        await Assert.That(full).Contains("Accessors.Name(entity) =");
        await Assert.That(version).Contains("Accessors.Version(entity) =");
        await Assert.That(version).DoesNotContain("Accessors.Name(entity)");

        // No version: asking for one is an error, never a full refresh.
        await Assert
            .That(BodyOf(plain, ".RefreshVersion<TColumns>("))
            .Contains("throw new global::System.InvalidOperationException(");
        await Assert
            .That(BodyOf(plain, ".Refresh<TColumns>("))
            .Contains("Accessors.Name(entity) =");
    }

    [Test]
    public async Task AnUnversionedShapeHasNoVersionColumn()
    {
        var plain = Persistence(Mappings, "PlainMapping");

        await Assert.That(plain).Contains("new string[] { \"id\" });");
        await Assert.That(plain).DoesNotContain("\"version\"");
    }

    [Test]
    public async Task DirtyCheckingNeverComparesTheVersion()
    {
        var ledger = Persistence(Mappings, "LedgerMapping");
        var changes = Between(ledger, ".Changes(", "BindId");

        await Assert.That(changes).Contains("snapshot.Name");
        await Assert.That(changes).DoesNotContain("snapshot.Version");
    }

    [Test]
    public async Task AnUpdateBindsTheChangedColumnsThenTheNextVersionThenTheKeyThenTheOldVersion()
    {
        var ledger = Persistence(Mappings, "LedgerMapping");
        var update = Between(ledger, ".BindUpdate(", "AttachLoaders");

        var next = update.IndexOf(
            "unchecked(Accessors.Version(entity) + 1)",
            System.StringComparison.Ordinal
        );

        var key = update.IndexOf("Accessors.Id(entity)", System.StringComparison.Ordinal);
        var old = update.LastIndexOf("Accessors.Version(entity)", System.StringComparison.Ordinal);

        await Assert
            .That(next)
            .IsGreaterThan(
                update.IndexOf("Accessors.Name(entity)", System.StringComparison.Ordinal)
            );

        await Assert.That(key).IsGreaterThan(next);
        await Assert.That(old).IsGreaterThan(key);
        await Assert.That(update).DoesNotContain("case 2:");
    }

    [Test]
    public async Task AnUpdateTakesTheVersionWriteAndBindsTheVersionOnlyWhenItIsChecked()
    {
        var ledger = Persistence(Mappings, "LedgerMapping");
        var update = Between(ledger, ".BindUpdate(", "AttachLoaders");

        const string checkedVersion = "if (version == global::Torpor.Sql.VersionWrite.Checked)";

        await Assert
            .That(update)
            .Contains("ColumnSet changes, global::Torpor.Sql.VersionWrite version, ");

        var key = update.IndexOf("Accessors.Id(entity)", System.StringComparison.Ordinal);

        var first = update.IndexOf(checkedVersion, System.StringComparison.Ordinal);
        var last = update.LastIndexOf(checkedVersion, System.StringComparison.Ordinal);

        await Assert.That(CountOf(update, checkedVersion)).IsEqualTo(2);
        await Assert.That(first).IsLessThan(key);
        await Assert.That(last).IsGreaterThan(key);
    }

    [Test]
    public async Task AnEmptySetIsRefusedOnlyAfterTheVersionWasWritten()
    {
        var ledger = Persistence(Mappings, "LedgerMapping");
        var plain = Persistence(Mappings, "PlainMapping");

        await Assert
            .That(Between(ledger, ".BindUpdate(", "AttachLoaders"))
            .Contains(
                "if (changes.IsEmpty && version == global::Torpor.Sql.VersionWrite.AlreadyWritten)"
            );

        await Assert
            .That(Between(plain, ".BindUpdate(", "AttachLoaders"))
            .Contains("if (changes.IsEmpty)");
    }

    private static int CountOf(string text, string part)
    {
        var count = 0;
        var at = text.IndexOf(part, System.StringComparison.Ordinal);

        while (at >= 0)
        {
            count++;
            at = text.IndexOf(part, at + part.Length, System.StringComparison.Ordinal);
        }

        return count;
    }

    [Test]
    public async Task TheVersionIsBoundForADeleteAndIncrementedWhenTheWriteIsAccepted()
    {
        var ledger = Persistence(Mappings, "LedgerMapping");

        await Assert
            .That(Between(ledger, ".BindVersion(", "AdvanceVersion"))
            .Contains("Accessors.Version(entity)");

        await Assert
            .That(Between(ledger, ".AdvanceVersion(", "Verify"))
            .Contains("unchecked { Accessors.Version(entity)++; }");
    }

    /// <summary>A locked read compares the row's version with a tracked entity's instead of overwriting it (ADR-0020).</summary>
    [Test]
    public async Task TheVersionColumnOfARowIsComparedWithTheEntitysVersion()
    {
        var compare = Between(
            Persistence(Mappings, "LedgerMapping"),
            ".MatchesRowVersion<",
            ".Capture("
        );

        await Assert.That(compare).Contains("var ordinal2 = columns[2];");

        await Assert
            .That(compare)
            .Contains(
                "return !reader.IsDBNull(ordinal2) && Accessors.Version(entity) == reader.GetInt32(ordinal2);"
            );
    }

    [Test]
    public async Task AnUnversionedEntityAlwaysAgreesWithItsRow()
    {
        var compare = Between(
            Persistence(Mappings, "PlainMapping"),
            ".MatchesRowVersion<",
            ".Capture("
        );

        await Assert.That(compare).Contains("return true;");
        await Assert.That(compare).DoesNotContain("reader.");
    }

    [Test]
    public async Task AnUnversionedEntityBindsAndAdvancesNothing()
    {
        var plain = Persistence(Mappings, "PlainMapping");

        await Assert
            .That(Between(plain, ".BindVersion(", "AdvanceVersion"))
            .DoesNotContain("sink.Add");

        await Assert.That(Between(plain, ".AdvanceVersion(", "Verify")).DoesNotContain("++");
    }

    [Test]
    public async Task AVersionPropertyOfALongIsReadAndWrittenThroughItsBackingField()
    {
        var journal = Persistence(Mappings, "JournalMapping");

        await Assert.That(journal).Contains("unchecked { Accessors.Revision(entity)++; }");
        await Assert.That(journal).Contains("Name = \"<Revision>k__BackingField\"");
    }

    [Test]
    [Arguments("Version<uint>(\"_version\")")]
    [Arguments("Version<byte>(\"_version\")")]
    [Arguments("Version<short>(\"_version\")")]
    public async Task ReportsTorp0038ForAVersionThatIsNotAPlainIntOrLong(string declaration)
    {
        var (run, output) = Run(WithVersion(declaration));

        // Only the mapping diagnostic: the member is emitted as a plain one, with no version code
        // that would not compile for its type.
        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0038"], CollectionOrdering.Matching);

        await Assert
            .That(
                Problems(output)
                    .Where(problem =>
                        !problem.StartsWith("Source0.cs", System.StringComparison.Ordinal)
                    )
            )
            .IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0039ForMoreThanOneVersion()
    {
        var mapping = WithVersion("Version<int>(\"_version\");\n        Version<int>(\"_other\")");

        var (run, _) = Run(mapping);

        await Assert.That(Ids(run)).Contains("TORP0039");
    }

    [Test]
    public async Task ReportsTheDuplicateMemberWhenTheVersionIsAlsoAField()
    {
        var mapping = WithVersion("Version<int>(\"_version\");\n        Field<int>(\"_version\")");

        var (run, _) = Run(mapping);

        await Assert.That(Ids(run)).Contains("TORP0008");
    }

    private static string WithVersion(string declaration) => $$"""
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
        }
        """;

    private static string Between(string source, string start, string end)
    {
        var from = source.IndexOf(start, System.StringComparison.Ordinal);
        var to = source.IndexOf(end, from + start.Length, System.StringComparison.Ordinal);

        return source[from..to];
    }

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

    private static string Persistence(string mappings, string mapping)
    {
        var (run, _) = Run(mappings);

        // A mapping also emits .Columns.g.cs; select only its persistence/snapshot source.
        return run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith($"{mapping}.g.cs", System.StringComparison.Ordinal)
            )
            .ToString();
    }

    /// <summary>The source from the first line that has <paramref name="signature"/> to the end of that member.</summary>
    private static string BodyOf(string source, string signature)
    {
        var start = source.IndexOf(signature, System.StringComparison.Ordinal);
        var end = source.IndexOf("\n    }\n", start, System.StringComparison.Ordinal);

        return source[start..end];
    }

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
