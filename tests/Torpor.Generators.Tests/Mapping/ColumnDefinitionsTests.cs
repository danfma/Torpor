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
        ];

        await Assert
            .That(string.Join("\n", DefinitionsOf(run)))
            .IsEqualTo(string.Join("\n", expected));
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
    private static string[] DefinitionsOf(GeneratorDriverRunResult run)
    {
        const string prefix = "new global::Torpor.Sql.ColumnDefinition(";

        return
        [
            .. PersistenceOf(run)
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.StartsWith(prefix, StringComparison.Ordinal))
                .Select(line => "(" + line[prefix.Length..].TrimEnd(','))
                .Select(line => line.EndsWith("),", StringComparison.Ordinal) ? line[..^1] : line),
        ];
    }

    private static string PersistenceOf(GeneratorDriverRunResult run) =>
        run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("LedgerMapping.g.cs", StringComparison.Ordinal)
            )
            .ToString();
}
