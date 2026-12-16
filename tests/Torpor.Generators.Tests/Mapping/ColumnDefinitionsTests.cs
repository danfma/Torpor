using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The column definitions generated persistence lists for schema validation (ADR-0029, Decision 3):
/// one per shape column, in shape order, with the provider type, whether the field holds null and
/// the database type the binder names.
/// </summary>
public sealed class ColumnDefinitionsTests
{
    private const string Domain = """
        // Fields only the generated accessors touch.
        #pragma warning disable CS0169, CS0414

        using System;

        namespace Shop;

        public enum Grade { Low, High }

        [Flags]
        public enum Perm { None = 0, Read = 1, Write = 2 }

        public enum Mood { Calm, Loud }

        public readonly record struct InvoiceId(Guid Value);

        public readonly record struct Revision(long Value);

        public readonly record struct RowVersion(uint Value);

        public readonly record struct Span(int Low, int? High);

        public sealed class Supplier
        {
            private Guid _id;
        }

        public sealed class Invoice
        {
            private InvoiceId _id;
            private int _version;
        }

        public sealed class NullableVersions
        {
            private Guid _id;
            private int? _counter;
            private Revision? _revision;
            private uint? _rawXmin;
            private RowVersion? _stamp;
        }

        public sealed class ConvertedRevisionHolder
        {
            public Guid Id { get; private set; }

            public Revision? Revision { get; private set; }
        }

        public sealed class NullableXminHolder
        {
            public Guid Id { get; private set; }

            public uint? RawXmin { get; private set; }
        }

        public sealed class ConvertedXminHolder
        {
            public Guid Id { get; private set; }

            public RowVersion? Stamp { get; private set; }
        }

        public sealed class Ledger
        {
            private Guid _id;
            private Guid _tenant;
            private uint _rowVersion;
            private string _name = "";
            private string? _note;
            private int? _count;
            private Grade _grade;
            private Grade? _previous;
            private Perm _perm;
            private Mood _mood;
            private Mood? _backup;
            private Guid? _optional;
            private byte[] _blob = [];
            private uint _sequence;
            private uint? _lastSequence;
            private Guid? _parentId;
            private InvoiceId? _invoiceId;
            private Span _span;
        }
        """;

    private const string Mapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class GuidConverter : Torpor.Conversion.IValueConverter<Guid, string>
        {
            public static string ToProvider(Guid value) => value.ToString();

            public static Guid FromProvider(string value) => Guid.Parse(value);
        }

        public sealed class InvoiceIdConverter : Torpor.Conversion.IValueConverter<InvoiceId, Guid>
        {
            public static Guid ToProvider(InvoiceId value) => value.Value;

            public static InvoiceId FromProvider(Guid value) => new(value);
        }

        public sealed class SupplierMapping : ClassMapping<Supplier>
        {
            public SupplierMapping()
            {
                Table("suppliers");
                Id<Guid>("_id");
            }
        }

        public sealed class InvoiceMapping : ClassMapping<Invoice>
        {
            public InvoiceMapping()
            {
                Table("invoices");
                Id<InvoiceId>("_id").ConvertedBy<InvoiceIdConverter, Guid>();
                Version<int>("_version");
            }
        }

        public sealed class RevisionConverter : Torpor.Conversion.IValueConverter<Revision, long>
        {
            public static long ToProvider(Revision value) => value.Value;

            public static Revision FromProvider(long value) => new(value);
        }

        public sealed class RowVersionConverter : Torpor.Conversion.IValueConverter<RowVersion, uint>
        {
            public static uint ToProvider(RowVersion value) => value.Value;

            public static RowVersion FromProvider(uint value) => new(value);
        }

        public sealed class NullableCounterMapping : ClassMapping<NullableVersions>
        {
            public NullableCounterMapping()
            {
                Table("nullable_counters");
                Id<Guid>("_id");
                Version<int?>("_counter");
            }
        }

        public sealed class NullableConvertedCounterMapping : ClassMapping<ConvertedRevisionHolder>
        {
            public NullableConvertedCounterMapping()
            {
                Table("converted_counters");
                Id<Guid>("<Id>k__BackingField");
                Version(holder => holder.Revision).ConvertedBy<RevisionConverter, Revision, long>();
            }
        }

        public sealed class NullableXminMapping : ClassMapping<NullableXminHolder>
        {
            public NullableXminMapping()
            {
                Table("nullable_xmins");
                Id<Guid>("<Id>k__BackingField");
                Version(holder => holder.RawXmin).Column("xmin").Generated(VersionGeneration.Always);
            }
        }

        public sealed class NullableConvertedXminMapping : ClassMapping<ConvertedXminHolder>
        {
            public NullableConvertedXminMapping()
            {
                Table("converted_xmins");
                Id<Guid>("<Id>k__BackingField");
                Version(holder => holder.Stamp)
                    .Column("xmin")
                    .Generated(VersionGeneration.Always)
                    .ConvertedBy<RowVersionConverter, RowVersion, uint>();
            }
        }

        public sealed class LedgerMapping : ClassMapping<Ledger>
        {
            public LedgerMapping()
            {
                Schema("billing");
                Table("ledgers");
                Id<Guid>("_id");
                TenantId<Guid>("_tenant");
                Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
                Field<string>("_name");
                Field<string?>("_note");
                Field<int?>("_count");
                Field<Grade>("_grade").AsString();
                Field<Grade?>("_previous").AsInteger();
                Field<Perm>("_perm").AsInteger();
                Field<Mood>("_mood").AsNativeEnum("billing.mood");
                Field<Mood?>("_backup").AsNativeEnum("billing.mood");
                Field<Guid?>("_optional").ConvertedBy<GuidConverter, Guid, string>();
                Field<byte[]>("_blob");
                Field<uint>("_sequence");
                Field<uint?>("_lastSequence");
                ManyToOne<Supplier?, Guid>("_parentId").KeyOnly().Column("parent_id");
                ManyToOne<Invoice?, InvoiceId>("_invoiceId").KeyOnly().Column("invoice_id");
                Component<Span>("_span", span =>
                {
                    span.Property(s => s.Low);
                    span.Property(s => s.High);
                });
            }
        }
        """;

    [Test]
    public async Task EveryShapeColumnIsDescribedInShapeOrderAndTheCodeCompiles()
    {
        var (run, output) = GeneratorHarness.Run(Domain, Mapping);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert
            .That(output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning))
            .IsEmpty();

        string[] expected =
        [
            "(\"id\", typeof(global::System.Guid), false)",
            "(\"tenant_id\", typeof(global::System.Guid), false)",
            "(\"xmin\", typeof(uint), false)",
            "(\"name\", typeof(string), false)",
            "(\"note\", typeof(string), true)",
            "(\"count\", typeof(int), true)",
            "(\"grade\", typeof(string), false)",
            "(\"previous\", typeof(int), true)",
            "(\"perm\", typeof(int), false)",
            "(\"mood\", typeof(string), false, \"billing.mood\")",
            "(\"backup\", typeof(string), true, \"billing.mood\")",
            "(\"optional\", typeof(string), true)",
            "(\"blob\", typeof(byte[]), false)",
            "(\"sequence\", typeof(uint), false)",
            "(\"last_sequence\", typeof(uint), true)",
            "(\"parent_id\", typeof(global::System.Guid), true)",
            "(\"invoice_id\", typeof(global::System.Guid), true)",
            "(\"span_low\", typeof(int), false)",
            "(\"span_high\", typeof(int), true)",
        ];

        await Assert
            .That(string.Join("\n", DefinitionsOf(run)))
            .IsEqualTo(string.Join("\n", expected));
    }

    [Test]
    public async Task ACounterVersionAndAConvertedIdentifierAreDescribedByTheirProviderTypes()
    {
        var (run, _) = GeneratorHarness.Run(Domain, Mapping);

        await Assert
            .That(string.Join("\n", DefinitionsOf(run, "InvoiceMapping.g.cs")))
            .IsEqualTo(
                "(\"id\", typeof(global::System.Guid), false)\n(\"version\", typeof(int), false)"
            );
    }

    [Test]
    [Arguments(
        "NullableCounterMapping.g.cs",
        "(\"id\", typeof(global::System.Guid), false)\n(\"counter\", typeof(int), false)"
    )]
    [Arguments(
        "NullableConvertedCounterMapping.g.cs",
        "(\"id\", typeof(global::System.Guid), false)\n(\"revision\", typeof(long), false)"
    )]
    [Arguments(
        "NullableXminMapping.g.cs",
        "(\"id\", typeof(global::System.Guid), false)\n(\"xmin\", typeof(uint), false)"
    )]
    [Arguments(
        "NullableConvertedXminMapping.g.cs",
        "(\"id\", typeof(global::System.Guid), false)\n(\"xmin\", typeof(uint), false)"
    )]
    public async Task NullableAndConvertedVersionsAlwaysExpectNonNullColumns(
        string generatedFile,
        string expected
    )
    {
        var (run, output) = GeneratorHarness.Run(Domain, Mapping);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert
            .That(output.GetDiagnostics().Where(d => d.Severity >= DiagnosticSeverity.Warning))
            .IsEmpty();

        await Assert.That(string.Join("\n", DefinitionsOf(run, generatedFile))).IsEqualTo(expected);
    }

    [Test]
    public async Task TheDefinitionsImplementTheContractExplicitly()
    {
        var (run, _) = GeneratorHarness.Run(Domain, Mapping);

        await Assert
            .That(PersistenceOf(run))
            .Contains(
                "static global::System.Collections.Generic.IReadOnlyList<global::Torpor.Sql.ColumnDefinition> global::Torpor.Sessions.IEntityPersistence<global::Shop.Ledger, global::System.Guid, LedgerSnapshot>.ColumnDefinitions => CachedColumnDefinitions;"
            );
    }

    /// <summary>The argument lists of the generated definitions, in order.</summary>
    private static string[] DefinitionsOf(
        GeneratorDriverRunResult run,
        string file = "LedgerMapping.g.cs"
    )
    {
        const string prefix = "new global::Torpor.Sql.ColumnDefinition(";

        return
        [
            .. PersistenceOf(run, file)
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
                .Select(line => "(" + line[prefix.Length..].TrimEnd(','))
                .Select(line => line.EndsWith("),", StringComparison.Ordinal) ? line[..^1] : line),
        ];
    }

    private static string PersistenceOf(
        GeneratorDriverRunResult run,
        string file = "LedgerMapping.g.cs"
    ) =>
        run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("." + file, StringComparison.Ordinal)
            )
            .ToString();
}
