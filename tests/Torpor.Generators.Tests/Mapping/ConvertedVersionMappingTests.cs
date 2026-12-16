using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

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

    private const string Converters = """
        using System;
        using Shop;
        using Torpor.Conversion;

        namespace Shop.Persistence;

        public sealed class RowVersionConverter : IValueConverter<RowVersion, uint>
        {
            public static uint ToProvider(RowVersion value) => value.Value;

            public static RowVersion FromProvider(uint value) => new(value);
        }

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

        public sealed class NullableProviderConverter : IValueConverter<SmallRevision, int?>
        {
            public static int? ToProvider(SmallRevision value) => value.Value;

            public static SmallRevision FromProvider(int? value) => new(value ?? 0);
        }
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
    public async Task AllAcceptedVersionFormsProduceNoDiagnostics(string declaration)
    {
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEmpty();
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
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0122"]);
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
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0123"]);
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
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0056"]);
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
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0038"]);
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
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0021"]);
    }

    [Test]
    public async Task ReportsTorp0025ForNullableProviderTypeOnConvertedVersion()
    {
        var (run, _) = Run(
            With(
                "Version<SmallRevision>(\"_smallRevision\").ConvertedBy<NullableProviderConverter, int?>()"
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0025"]);
    }

    [Test]
    public async Task ReportsTorp0013ForRepeatedConvertedByOnVersion()
    {
        var (run, _) = Run(
            With(
                "Version<Revision>(\"_revision\").ConvertedBy<RevisionConverter, long>().ConvertedBy<RevisionConverter, long>()"
            )
        );

        await Assert.That(Ids(run)).IsEquivalentTo(["TORP0013"]);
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
        var (run, _) = Run(With(declaration));

        await Assert.That(Ids(run)).IsEquivalentTo([expectedId]);
    }

    private static string With(string declaration) => $$"""
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        {{Converters}}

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
}
