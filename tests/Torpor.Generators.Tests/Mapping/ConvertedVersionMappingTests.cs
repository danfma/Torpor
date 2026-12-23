using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// Converted and nullable <c>Version&lt;T&gt;</c> declarations (ADR-0030, Decisions 3 and 6):
/// accepted DSL shapes, diagnostics TORP0122, TORP0123, updated TORP0038 and TORP0056, converter
/// diagnostics (TORP0021, TORP0025), and precedence.
/// </summary>
public sealed class ConvertedVersionMappingTests
{
    private const string Domain = """
        using System;

        namespace Shop;

        public readonly record struct RowVersion(uint Value);

        public readonly record struct Revision(long Value);

        public readonly record struct SmallRevision(int Value);

        public struct PlainVersion
        {
            public int Value { get; init; }
        }

        public enum VersionTag
        {
            First = 1,
        }

        public sealed class ClassVersion
        {
            public int Value { get; init; }
        }

        public sealed class Ledger
        {
            private Guid _id;
            private string _name = "";
            private uint? _optionalXmin;
            private int? _optionalInt;
            private long? _optionalLong;
            private RowVersion _rowVersion;
            private RowVersion? _optionalRowVersion;
            private Revision _revision;
            private Revision? _optionalRevision;
            private SmallRevision _smallRevision;
            private SmallRevision? _optionalSmallRevision;
            private PlainVersion _plainVersion;
            private PlainVersion? _optionalPlainVersion;
            private ClassVersion _nonNullClassVersion = new();
            private ClassVersion? _classVersion;
            private VersionTag _enumVersion;
            private VersionTag? _optionalEnumVersion;
            private string _nonNullTextVersion = "";
            private string? _textVersion;
            private byte? _byteVersion;
            private Guid _guidVersion;

            public RowVersion? Stamp { get; private set; }

            public Revision? Counter { get; private set; }

            public uint? OptionalStamp { get; private set; }

            public int? OptionalCounter { get; private set; }
        }
        """;

    private const string ValidConverters = """
        using System;
        using Shop;
        using Torpor.Conversion;

        namespace Shop.Persistence;

        public sealed class RowVersionConverter : IValueConverter<RowVersion, uint>
        {
            public static uint ToProvider(RowVersion value) => value.Value;

            public static RowVersion FromProvider(uint value) => new(value);
        }

        public sealed class RevisionConverter : IValueConverter<Revision, long>
        {
            public static long ToProvider(Revision value) => value.Value;

            public static Revision FromProvider(long value) => new(value);
        }

        public sealed class SmallRevisionConverter : IValueConverter<SmallRevision, int>
        {
            public static int ToProvider(SmallRevision value) => value.Value;

            public static SmallRevision FromProvider(int value) => new(value);
        }

        public sealed class PlainVersionConverter : IValueConverter<PlainVersion, int>
        {
            public static int ToProvider(PlainVersion value) => value.Value;

            public static PlainVersion FromProvider(int value) => new() { Value = value };
        }

        public sealed class RowVersionTextConverter : IValueConverter<RowVersion, string>
        {
            public static string ToProvider(RowVersion value) => value.Value.ToString();

            public static RowVersion FromProvider(string value) => new(uint.Parse(value));
        }

        public sealed class RevisionGuidConverter : IValueConverter<Revision, Guid>
        {
            public static Guid ToProvider(Revision value) => Guid.Empty;

            public static Revision FromProvider(Guid value) => new(1);
        }

        public sealed class ClassVersionConverter : IValueConverter<ClassVersion, int>
        {
            public static int ToProvider(ClassVersion value) => value.Value;

            public static ClassVersion FromProvider(int value) => new() { Value = value };
        }

        public sealed class EnumVersionConverter : IValueConverter<VersionTag, int>
        {
            public static int ToProvider(VersionTag value) => (int)value;

            public static VersionTag FromProvider(int value) => (VersionTag)value;
        }

        public sealed class TextVersionConverter : IValueConverter<string, int>
        {
            public static int ToProvider(string value) => int.Parse(value);

            public static string FromProvider(int value) => value.ToString();
        }
        """;

    private const string NullableTypeConverters = """
        using Shop;
        using Torpor.Conversion;

        namespace Shop.Persistence;

        #pragma warning disable CS8714
        public sealed class NullableRowVersionConverter : IValueConverter<RowVersion?, uint>
        {
            public static uint ToProvider(RowVersion? value) => value?.Value ?? 0;

            public static RowVersion? FromProvider(uint value) => new(value);
        }

        public sealed class NullableRevisionConverter : IValueConverter<Revision?, long>
        {
            public static long ToProvider(Revision? value) => value?.Value ?? 0;

            public static Revision? FromProvider(long value) => new(value);
        }

        public sealed class NullableProviderConverter : IValueConverter<SmallRevision, int?>
        {
            public static int? ToProvider(SmallRevision value) => value.Value;

            public static SmallRevision FromProvider(int? value) => new(value ?? 0);
        }
        #pragma warning restore CS8714
        """;

    [Test]
    [Arguments(
        "Version<uint?>(\"_optionalXmin\").Column(\"xmin\").Generated(VersionGeneration.Always)"
    )]
    [Arguments(
        "Version(l => l.OptionalStamp).Column(\"xmin\").Generated(VersionGeneration.Always)"
    )]
    [Arguments("Version<int?>(\"_optionalInt\")")]
    [Arguments("Version<long?>(\"_optionalLong\").Generated(VersionGeneration.Never)")]
    [Arguments("Version(l => l.OptionalCounter)")]
    [Arguments(
        "Version<RowVersion>(\"_rowVersion\").Column(\"xmin\").Generated(VersionGeneration.Always).ConvertedBy<RowVersionConverter, uint>()"
    )]
    [Arguments(
        "Version<RowVersion?>(\"_optionalRowVersion\").Column(\"xmin\").Generated(VersionGeneration.Always).ConvertedBy<RowVersionConverter, RowVersion, uint>()"
    )]
    [Arguments(
        "Version<RowVersion?>(\"_optionalRowVersion\").ConvertedBy<RowVersionConverter, RowVersion, uint>().Generated(VersionGeneration.Always).Column(\"xmin\")"
    )]
    [Arguments(
        "Version(l => l.Stamp).Column(\"xmin\").Generated(VersionGeneration.Always).ConvertedBy<RowVersionConverter, RowVersion, uint>()"
    )]
    [Arguments("Version<Revision>(\"_revision\").ConvertedBy<RevisionConverter, long>()")]
    [Arguments(
        "Version<Revision?>(\"_optionalRevision\").ConvertedBy<RevisionConverter, Revision, long>()"
    )]
    [Arguments("Version(l => l.Counter).ConvertedBy<RevisionConverter, Revision, long>()")]
    [Arguments(
        "Version<SmallRevision>(\"_smallRevision\").ConvertedBy<SmallRevisionConverter, int>()"
    )]
    [Arguments(
        "Version<SmallRevision?>(\"_optionalSmallRevision\").ConvertedBy<SmallRevisionConverter, SmallRevision, int>()"
    )]
    [Arguments(
        "Version<PlainVersion>(\"_plainVersion\").ConvertedBy<PlainVersionConverter, int>()"
    )]
    [Arguments(
        "Version<PlainVersion?>(\"_optionalPlainVersion\").ConvertedBy<PlainVersionConverter, PlainVersion, int>()"
    )]
    public async Task AllAcceptedVersionFormsProduceNoDiagnosticsAndCompile(string declaration)
    {
        var (run, output) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    public async Task GeneratedNullableConvertedVersionEmitsConverterAndNonNullSchema()
    {
        const string declaration =
            "Version<RowVersion?>(\"_optionalRowVersion\").Column(\"xmin\").Generated(VersionGeneration.Always).ConvertedBy<RowVersionConverter, RowVersion, uint>()";

        var (run, output) = Run(With(declaration));
        var persistence = Persistence(run);
        var columns = Columns(run);
        var registry = Registry(run);

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        await Assert
            .That(persistence)
            .Contains("new global::Torpor.Sql.ColumnDefinition(\"xmin\", typeof(uint), false)");

        const string rowFromProvider =
            "__FromProvider<global::Shop.Persistence.RowVersionConverter, global::Shop.RowVersion, uint>";

        const string rowToProvider =
            "__ToProvider<global::Shop.Persistence.RowVersionConverter, global::Shop.RowVersion, uint>";

        var matches = Between(persistence, ".MatchesRowVersion<", ".Capture(");

        await Assert
            .That(matches)
            .Contains("if (Accessors.OptionalRowVersion(entity) is not { } current)");
        await Assert.That(matches).Contains("return false;");
        await Assert.That(matches).Contains("!reader.IsDBNull(");
        await Assert
            .That(matches)
            .Contains($"{rowToProvider}(current) == reader.GetFieldValue<uint>(");
        await Assert.That(matches).DoesNotContain("EqualityComparer");
        await Assert.That(matches).DoesNotContain(rowFromProvider);

        var insert = Between(persistence, ".BindInsert(", ".BindUpdate(");

        await Assert.That(insert).DoesNotContain("OptionalRowVersion");

        var update = Between(persistence, ".BindUpdate(", ".BindVersion(");

        await Assert
            .That(update)
            .Contains("if (Accessors.OptionalRowVersion(entity) is { } value2)");
        await Assert
            .That(update)
            .Contains($"sink.Add<int>(unchecked((int){rowToProvider}(value2)));");
        await Assert.That(update).Contains("sink.AddNull<int>();");
        await Assert.That(update).DoesNotContain("+ 1");

        var bindVersion = Between(persistence, ".BindVersion(", ".AdvanceVersion(");

        await Assert
            .That(bindVersion)
            .Contains($"sink.Add<int>(unchecked((int){rowToProvider}(value2)));");
        await Assert.That(bindVersion).Contains("sink.AddNull<int>();");

        var advance = Between(persistence, ".AdvanceVersion(", ".AcceptGeneratedVersion(");

        await Assert.That(advance).DoesNotContain("OptionalRowVersion");

        var acceptGenerated = Between(
            persistence,
            ".AcceptGeneratedVersion(",
            ".AcceptInsertedVersion("
        );

        await Assert
            .That(acceptGenerated)
            .Contains($"Accessors.OptionalRowVersion(entity) = {rowFromProvider}(version);");

        var acceptInserted = Between(
            persistence,
            ".AcceptInsertedVersion(",
            ".VerifyGeneratedVersion("
        );

        await Assert.That(acceptInserted).DoesNotContain("OptionalRowVersion");

        var verifyGenerated = Between(persistence, ".VerifyGeneratedVersion(", ".AttachLoaders(");

        await Assert.That(verifyGenerated).Contains($"_ = {rowFromProvider}(version);");
        await Assert.That(columns).DoesNotContain("OptionalRowVersion");

        await Assert
            .That(registry)
            .Contains(
                "catalog.AddStructConversion<global::Shop.RowVersion, uint, global::Shop.Persistence.RowVersionConverter>();"
            );
    }

    [Test]
    public async Task NullableConvertedCounterEmitsSeedNextValueAndAcceptInsertedVersion()
    {
        const string declaration =
            "Version<Revision?>(\"_optionalRevision\").ConvertedBy<RevisionConverter, Revision, long>()";

        const string revFromProvider =
            "__FromProvider<global::Shop.Persistence.RevisionConverter, global::Shop.Revision, long>";

        const string revToProvider =
            "__ToProvider<global::Shop.Persistence.RevisionConverter, global::Shop.Revision, long>";

        var (run, output) = Run(With(declaration));
        var persistence = Persistence(run);
        var columns = Columns(run);
        var registry = Registry(run);

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        await Assert
            .That(persistence)
            .Contains(
                "new global::Torpor.Sql.ColumnDefinition(\"optional_revision\", typeof(long), false)"
            );

        var matches = Between(persistence, ".MatchesRowVersion<", ".Capture(");

        await Assert
            .That(matches)
            .Contains("if (Accessors.OptionalRevision(entity) is not { } current)");
        await Assert.That(matches).Contains("return false;");
        await Assert.That(matches).Contains($"{revToProvider}(current) == reader.GetInt64(");
        await Assert.That(matches).DoesNotContain("EqualityComparer");
        await Assert.That(matches).DoesNotContain(revFromProvider);

        var insert = Between(persistence, ".BindInsert(", ".BindUpdate(");

        await Assert.That(insert).Contains("if (Accessors.OptionalRevision(entity) is { } value2)");
        await Assert.That(insert).Contains($"sink.Add<long>({revToProvider}(value2));");
        await Assert.That(insert).Contains($"_ = {revFromProvider}(1L);");
        await Assert.That(insert).Contains("sink.Add<long>(1L);");

        var update = Between(persistence, ".BindUpdate(", ".BindVersion(");

        await Assert.That(update).Contains("if (Accessors.OptionalRevision(entity) is { } next2)");
        await Assert
            .That(update)
            .Contains($"var nextValue2 = unchecked({revToProvider}(next2) + 1);");
        await Assert.That(update).Contains($"_ = {revFromProvider}(nextValue2);");
        await Assert.That(update).Contains("sink.Add<long>(nextValue2);");
        await Assert.That(update).Contains("sink.AddNull<long>();");

        var bindVersion = Between(persistence, ".BindVersion(", ".AdvanceVersion(");

        await Assert.That(bindVersion).Contains($"sink.Add<long>({revToProvider}(value2));");
        await Assert.That(bindVersion).Contains("sink.AddNull<long>();");

        var advance = Between(persistence, ".AdvanceVersion(", ".AcceptGeneratedVersion(");

        await Assert
            .That(advance)
            .Contains("if (Accessors.OptionalRevision(entity) is { } current)");
        await Assert
            .That(advance)
            .Contains(
                $"Accessors.OptionalRevision(entity) = {revFromProvider}(unchecked({revToProvider}(current) + 1));"
            );

        var acceptInserted = Between(
            persistence,
            ".AcceptInsertedVersion(",
            ".VerifyGeneratedVersion("
        );

        await Assert
            .That(acceptInserted)
            .Contains("if (Accessors.OptionalRevision(entity) is null)");
        await Assert
            .That(acceptInserted)
            .Contains($"Accessors.OptionalRevision(entity) = {revFromProvider}(1L);");

        var verifyGenerated = Between(persistence, ".VerifyGeneratedVersion(", ".AttachLoaders(");

        await Assert.That(verifyGenerated).DoesNotContain("FromProvider");

        await Assert
            .That(columns)
            .Contains("Column<global::Shop.Ledger, global::Shop.Revision> OptionalRevision");

        await Assert
            .That(registry)
            .Contains(
                "catalog.AddStructConversion<global::Shop.Revision, long, global::Shop.Persistence.RevisionConverter>();"
            );
    }

    [Test]
    public async Task NonNullableConvertedCounterBindsAndAdvancesDirectlyWithoutSeed()
    {
        const string declaration =
            "Version<Revision>(\"_revision\").ConvertedBy<RevisionConverter, long>()";

        const string revFromProvider =
            "__FromProvider<global::Shop.Persistence.RevisionConverter, global::Shop.Revision, long>";

        const string revToProvider =
            "__ToProvider<global::Shop.Persistence.RevisionConverter, global::Shop.Revision, long>";

        var (run, output) = Run(With(declaration));
        var persistence = Persistence(run);

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        var insert = Between(persistence, ".BindInsert(", ".BindUpdate(");

        await Assert
            .That(insert)
            .Contains($"sink.Add<long>({revToProvider}(Accessors.Revision(entity)));");
        await Assert.That(insert).DoesNotContain("1L");

        var update = Between(persistence, ".BindUpdate(", ".BindVersion(");

        await Assert
            .That(update)
            .Contains(
                $"var nextValue2 = unchecked({revToProvider}(Accessors.Revision(entity)) + 1);"
            );
        await Assert.That(update).Contains($"_ = {revFromProvider}(nextValue2);");
        await Assert.That(update).Contains("sink.Add<long>(nextValue2);");
        await Assert.That(update).DoesNotContain("AddNull");

        var advance = Between(persistence, ".AdvanceVersion(", ".AcceptGeneratedVersion(");

        await Assert
            .That(advance)
            .Contains(
                $"Accessors.Revision(entity) = {revFromProvider}(unchecked({revToProvider}(Accessors.Revision(entity)) + 1));"
            );

        var acceptInserted = Between(
            persistence,
            ".AcceptInsertedVersion(",
            ".VerifyGeneratedVersion("
        );

        await Assert.That(acceptInserted).DoesNotContain("Revision");
    }

    [Test]
    public async Task NullableUnconvertedCounterBindsSeedIncrementsWithOperatorAndFillsOnAccept()
    {
        const string declaration = "Version<int?>(\"_optionalInt\")";

        var (run, output) = Run(With(declaration));
        var persistence = Persistence(run);
        var columns = Columns(run);

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        var insert = Between(persistence, ".BindInsert(", ".BindUpdate(");

        await Assert.That(insert).Contains("sink.Add<int>(1);");

        var update = Between(persistence, ".BindUpdate(", ".BindVersion(");

        await Assert.That(update).Contains("sink.Add<int>(unchecked(next2 + 1));");
        await Assert.That(update).Contains("sink.AddNull<int>();");

        var advance = Between(persistence, ".AdvanceVersion(", ".AcceptGeneratedVersion(");

        await Assert.That(advance).Contains("unchecked { Accessors.OptionalInt(entity)++; }");

        var acceptInserted = Between(
            persistence,
            ".AcceptInsertedVersion(",
            ".VerifyGeneratedVersion("
        );

        await Assert.That(acceptInserted).Contains("if (Accessors.OptionalInt(entity) is null)");
        await Assert.That(acceptInserted).Contains("Accessors.OptionalInt(entity) = 1;");

        await Assert.That(columns).Contains("Column<global::Shop.Ledger, int> OptionalInt");
    }

    [Test]
    public async Task UnversionedEntityEmitsEmptyAcceptInsertedVersion()
    {
        const string mapping = """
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
                }
            }
            """;

        var (run, output) = Run(mapping);
        var acceptInserted = Between(
            Persistence(run),
            ".AcceptInsertedVersion(",
            ".VerifyGeneratedVersion("
        );

        await Assert.That(Ids(run)).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(acceptInserted).DoesNotContain("=");
    }

    [Test]
    [Arguments("Version<RowVersion>(\"_rowVersion\").ConvertedBy<RowVersionConverter, uint>()")]
    [Arguments(
        "Version<RowVersion?>(\"_optionalRowVersion\").ConvertedBy<RowVersionConverter, RowVersion, uint>()"
    )]
    [Arguments(
        "Version<RowVersion>(\"_rowVersion\").ConvertedBy<RowVersionTextConverter, string>()"
    )]
    [Arguments("Version<Revision>(\"_revision\").ConvertedBy<RevisionGuidConverter, Guid>()")]
    [Arguments(
        "Version<Revision>(\"_revision\").Column(\"xmin\").Generated(VersionGeneration.Always).ConvertedBy<RevisionConverter, long>()"
    )]
    [Arguments(
        "Version<Revision?>(\"_optionalRevision\").Column(\"xmin\").Generated(VersionGeneration.Always).ConvertedBy<RevisionConverter, Revision, long>()"
    )]
    [Arguments(
        "Version<SmallRevision>(\"_smallRevision\").Column(\"xmin\").Generated(VersionGeneration.Always).ConvertedBy<SmallRevisionConverter, int>()"
    )]
    [Arguments(
        "Version<RowVersion>(\"_rowVersion\").Column(\"xmin\").Generated(VersionGeneration.Always).ConvertedBy<RowVersionTextConverter, string>()"
    )]
    public async Task ReportsTorp0122WhenConvertedVersionUsesWrongProviderType(string declaration)
    {
        var (run, output) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0122"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    [Arguments(
        "Version<ClassVersion>(\"_nonNullClassVersion\").ConvertedBy<ClassVersionConverter, int>()"
    )]
    [Arguments("Version<VersionTag>(\"_enumVersion\").ConvertedBy<EnumVersionConverter, int>()")]
    [Arguments(
        "Version<VersionTag?>(\"_optionalEnumVersion\").ConvertedBy<EnumVersionConverter, VersionTag, int>()"
    )]
    [Arguments("Version<string>(\"_nonNullTextVersion\").ConvertedBy<TextVersionConverter, int>()")]
    public async Task ReportsTorp0123WhenConvertedVersionIsNotAStruct(string declaration)
    {
        var (run, output) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0123"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    [Arguments(
        "Version<RowVersion>(\"_rowVersion\").Generated(VersionGeneration.Always).ConvertedBy<RowVersionConverter, uint>()"
    )]
    [Arguments(
        "Version<RowVersion?>(\"_optionalRowVersion\").Column(\"ver\").Generated(VersionGeneration.Always).ConvertedBy<RowVersionConverter, RowVersion, uint>()"
    )]
    [Arguments(
        "Version<int?>(\"_optionalInt\").Column(\"xmin\").Generated(VersionGeneration.Always)"
    )]
    [Arguments(
        "Version<string?>(\"_textVersion\").Column(\"xmin\").Generated(VersionGeneration.Always)"
    )]
    public async Task ReportsTorp0056ForInvalidGeneratedVersion(string declaration)
    {
        var (run, output) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0056"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    [Arguments("Version<uint?>(\"_optionalXmin\")")]
    [Arguments("Version<string?>(\"_textVersion\")")]
    [Arguments("Version<byte?>(\"_byteVersion\")")]
    [Arguments("Version<Guid>(\"_guidVersion\")")]
    [Arguments("Version<PlainVersion>(\"_plainVersion\")")]
    [Arguments("Version<RowVersion>(\"_rowVersion\")")]
    [Arguments("Version<VersionTag>(\"_enumVersion\")")]
    public async Task ReportsOnlyTorp0038ForInvalidUnconvertedCounterVersion(string declaration)
    {
        var (run, output) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0038"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    [Arguments(
        "Version<RowVersion?>(\"_optionalRowVersion\").Column(\"xmin\").Generated(VersionGeneration.Always).ConvertedBy<NullableRowVersionConverter, uint>()"
    )]
    [Arguments(
        "Version<Revision?>(\"_optionalRevision\").ConvertedBy<NullableRevisionConverter, long>()"
    )]
    public async Task ReportsTorp0021ForInstanceConvertedByOnNullableVersion(string declaration)
    {
        var (run, output) = Run(ValidConverters, NullableTypeConverters, With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0021"], CollectionOrdering.Matching);
        await Assert
            .That(
                Problems(output)
                    .Where(problem =>
                        !problem.StartsWith("Source2.cs", System.StringComparison.Ordinal)
                    )
            )
            .IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0025ForNullableProviderTypeOnConvertedVersion()
    {
        var (run, output) = Run(
            ValidConverters,
            NullableTypeConverters,
            With(
                "Version<SmallRevision>(\"_smallRevision\").ConvertedBy<NullableProviderConverter, int?>()"
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0025"], CollectionOrdering.Matching);
        await Assert
            .That(
                Problems(output)
                    .Where(problem =>
                        !problem.StartsWith("Source2.cs", System.StringComparison.Ordinal)
                    )
            )
            .IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0013ForRepeatedConvertedByOnVersion()
    {
        var (run, output) = Run(
            With(
                "Version<Revision>(\"_revision\").ConvertedBy<RevisionConverter, long>().ConvertedBy<RevisionConverter, long>()"
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0013"], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
    }

    [Test]
    [Arguments(
        "Version<ClassVersion>(\"_nonNullClassVersion\").Column(\"xmin\").Generated((VersionGeneration)7).ConvertedBy<ClassVersionConverter, int>()",
        "TORP0058"
    )]
    [Arguments(
        "Version<RowVersion?>(\"_optionalRowVersion\").Column(\"xmin\").Generated((VersionGeneration)7).ConvertedBy<RowVersionConverter, RowVersion, uint>()",
        "TORP0058"
    )]
    [Arguments(
        "Version<ClassVersion>(\"_nonNullClassVersion\").Column(\"xmin\").Generated(VersionGeneration.Always).ConvertedBy<ClassVersionConverter, int>()",
        "TORP0123"
    )]
    [Arguments(
        "Version<VersionTag?>(\"_optionalEnumVersion\").Column(\"ver\").Generated(VersionGeneration.Always).ConvertedBy<EnumVersionConverter, VersionTag, int>()",
        "TORP0123"
    )]
    [Arguments(
        "Version<Revision>(\"_revision\").Column(\"ver\").Generated(VersionGeneration.Always).ConvertedBy<RevisionConverter, long>()",
        "TORP0122"
    )]
    [Arguments(
        "Version<RowVersion>(\"_rowVersion\").Column(\"xmin\").ConvertedBy<RowVersionConverter, uint>()",
        "TORP0122"
    )]
    [Arguments(
        "Version<Revision>(\"_revision\").Column(\"xmin\").ConvertedBy<RevisionConverter, long>()",
        "TORP0057"
    )]
    public async Task EnforcesDecision6DiagnosticPrecedence(string declaration, string expectedId)
    {
        var (run, output) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo([expectedId], CollectionOrdering.Matching);
        await Assert.That(Problems(output)).IsEmpty();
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
        }
        """;

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(string mappingSource) =>
        Run(ValidConverters, mappingSource);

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

    private static List<string> Problems(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];

    private static string Persistence(GeneratorDriverRunResult run) =>
        TreeEndingWith(run, "LedgerMapping.g.cs");

    private static string Columns(GeneratorDriverRunResult run) =>
        TreeEndingWith(run, "LedgerMapping.Columns.g.cs");

    private static string Registry(GeneratorDriverRunResult run) =>
        TreeEndingWith(run, "TorporMappings.g.cs");

    private static string TreeEndingWith(GeneratorDriverRunResult run, string suffix) =>
        run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith(suffix, System.StringComparison.Ordinal)
            )
            .ToString();

    private static string Between(string source, string start, string end)
    {
        var from = source.IndexOf(start, System.StringComparison.Ordinal);
        var to = source.IndexOf(end, from + start.Length, System.StringComparison.Ordinal);

        return source[from..to];
    }
}
