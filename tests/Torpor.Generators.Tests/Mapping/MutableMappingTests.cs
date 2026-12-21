using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// <c>Mutable(false)</c> (ADR-0032, Decision 7): the generated persistence keeps an empty snapshot,
/// captures and compares nothing, refuses an update and creates its shape with
/// <c>mutable: false</c>; an unreadable call is TORP0135, and a collection that deletes its orphans
/// on an immutable owner is TORP0136.
/// </summary>
public sealed class MutableMappingTests
{
    private const string Domain = """
        using System;
        using System.Collections.Generic;
        using Shop.Kernel;

        namespace Shop;

        public sealed class Bulletin
        {
            private Guid _id;
            private Guid _tenant;
            private string _text = "";
            private int _version;
            private uint _rowVersion;
            private IList<BulletinLine> _lines = new List<BulletinLine>();
        }

        public sealed class BulletinLine
        {
            private Guid _id;
            private string _text = "";
            private Reference<Bulletin, Guid> _bulletin;
        }
        """;

    private const string LineMapping = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class BulletinLineMapping : ClassMapping<BulletinLine>
        {
            public BulletinLineMapping()
            {
                Table("bulletin_lines");
                Id<Guid>("_id");
                Field<string>("_text");
                ManyToOne<Bulletin, Guid>("_bulletin");
            }
        }
        """;

    private const string Counter = """Version<int>("_version");""";

    private const string Generated =
        """Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);""";

    private const string Tenant = """TenantId<Guid>("_tenant");""";

    [Test]
    public async Task AnImmutableEntityKeepsAnEmptySnapshotAndCapturesAndComparesNothing()
    {
        var (run, output) = Run(Bulletin("Mutable(false);", Counter));

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        var persistence = PersistenceOf(run);

        await Assert.That(persistence).Contains("internal readonly struct BulletinSnapshot { }");
        await Assert
            .That(persistence)
            .Contains(".Capture(global::Shop.Bulletin entity) => default;");
        await Assert.That(Between(persistence, ".Changes(", ".BindId(")).Contains("=> default;");
        await Assert.That(persistence).DoesNotContain("snapshot.Text");
    }

    [Test]
    public async Task AnImmutableEntitysUpdateThrowsNotSupportedNamingTheEntity()
    {
        var (run, _) = Run(Bulletin("Mutable(false);", Counter));
        var update = Between(PersistenceOf(run), ".BindUpdate(", ".BindVersion(");

        await Assert.That(update).Contains("throw new global::System.NotSupportedException(");
        await Assert
            .That(update)
            .Contains("Bulletin is mapped Mutable(false), so it is never updated.");
        await Assert.That(update).DoesNotContain("switch (ordinal)");
    }

    [Test]
    [Arguments("", "null, null, null, versionGenerated: false, mutable: false);")]
    [Arguments(Counter, "\"version\", null, null, versionGenerated: false, mutable: false);")]
    [Arguments(Generated, "\"xmin\", null, null, versionGenerated: true, mutable: false);")]
    [Arguments(
        Counter + Tenant,
        "\"version\", \"tenant_id\", typeof(global::System.Guid), versionGenerated: false, mutable: false);"
    )]
    public async Task AnImmutableEntitysShapeIsCreatedWithMutableFalseAndCompiles(
        string members,
        string arguments
    )
    {
        var (run, output) = Run(Bulletin("Mutable(false);", members));

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(PersistenceOf(run)).Contains($"new string[] {{ \"id\" }}, {arguments}");
    }

    [Test]
    [Arguments("Mutable(true);")]
    [Arguments("")]
    public async Task AMutableEntityIsGeneratedAsWithoutTheCall(string call)
    {
        var (run, output) = Run(Bulletin(call, Counter));

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();

        var persistence = PersistenceOf(run);

        await Assert.That(persistence).DoesNotContain("mutable:");
        await Assert.That(persistence).Contains("public BulletinSnapshot(");
        await Assert.That(persistence).Contains("snapshot.Text");
    }

    [Test]
    public async Task TheFlagMayBeAConstantAndComeAfterTheMembers()
    {
        var (run, output) = Run(
            Bulletin("", Counter + "Mutable(IsMutable);", "private const bool IsMutable = false;")
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(PersistenceOf(run)).Contains("mutable: false);");
    }

    [Test]
    [Arguments(
        "Mutable(DateTime.UtcNow.Ticks > 0);",
        "its argument is not a compile-time constant true or false"
    )]
    [Arguments("Mutable(Flag);", "its argument is not a compile-time constant true or false")]
    [Arguments(
        "Mutable(false); Mutable(false);",
        "it is called more than once; an entity is mutable or not"
    )]
    public async Task AnUnreadableMutableIsTorp0135AndGeneratesNothing(string calls, string reason)
    {
        var (run, _) = Run(Bulletin(calls, Counter, "private static readonly bool Flag = false;"));
        var problem = run.Diagnostics.Single();

        await Assert.That(problem.Id).IsEqualTo("TORP0135");
        await Assert.That(problem.Severity).IsEqualTo(DiagnosticSeverity.Error);
        await Assert
            .That(problem.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo($"The Mutable call of 'Bulletin' cannot be read: {reason}");
        await Assert
            .That(run.GeneratedTrees.Any(tree => tree.FilePath.Contains("BulletinMapping")))
            .IsFalse();
    }

    [Test]
    public async Task ASecondCallIsTorp0135EvenWhenTheFirstWasUnreadable()
    {
        var (run, _) = Run(
            Bulletin(
                "Mutable(Flag); Mutable(true);",
                Counter,
                "private static readonly bool Flag = false;"
            )
        );

        await Assert
            .That(
                run.Diagnostics.Select(problem => problem.GetMessage(CultureInfo.InvariantCulture))
            )
            .IsEquivalentTo(
                [
                    "The Mutable call of 'Bulletin' cannot be read: its argument is not a compile-time constant true or false",
                    "The Mutable call of 'Bulletin' cannot be read: it is called more than once; an entity is mutable or not",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    [Arguments("Cascade.All | Cascade.DeleteOrphans")]
    [Arguments("Cascade.DeleteOrphans")]
    public async Task AnImmutableOwnersCollectionThatDeletesOrphansIsTorp0136(string cascade)
    {
        var (run, output) = Run(Bulletin("Mutable(false);", Counter + Lines(cascade)), LineMapping);
        var problem = run.Diagnostics.Single();

        await Assert.That(problem.Id).IsEqualTo("TORP0136");
        await Assert.That(problem.Severity).IsEqualTo(DiagnosticSeverity.Warning);
        await Assert
            .That(problem.GetMessage(CultureInfo.InvariantCulture))
            .IsEqualTo("'Bulletin' is immutable, so its collection '_lines' never deletes orphans");
        await Assert
            .That(
                problem
                    .Location.SourceTree!.ToString()
                    .Substring(problem.Location.SourceSpan.Start, 9)
            )
            .IsEqualTo("OneToMany");

        // A warning: the mapping is still generated.
        await Assert.That(Problems(output)).IsEmpty();
        await Assert.That(PersistenceOf(run)).Contains("mutable: false);");
    }

    [Test]
    [Arguments("Mutable(false);", "Cascade.All")]
    [Arguments("Mutable(true);", "Cascade.All | Cascade.DeleteOrphans")]
    [Arguments("", "Cascade.All | Cascade.DeleteOrphans")]
    public async Task ACollectionThatKeepsItsOrphansOrAMutableOwnerIsNoWarning(
        string call,
        string cascade
    )
    {
        var (run, output) = Run(Bulletin(call, Counter + Lines(cascade)), LineMapping);

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Problems(output)).IsEmpty();
    }

    private static string Lines(string cascade) =>
        $"""OneToMany<BulletinLine>("_lines").Inverse("_bulletin").Cascade({cascade});""";

    private static string Bulletin(string call, string members, string fields = "") => $$"""
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class BulletinMapping : ClassMapping<Bulletin>
        {
            {{fields}}

            public BulletinMapping()
            {
                Table("bulletins");
                {{call}}
                Id<Guid>("_id");
                Field<string>("_text");
                {{members}}
            }
        }
        """;

    private static string PersistenceOf(GeneratorDriverRunResult run) =>
        run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("BulletinMapping.g.cs", StringComparison.Ordinal)
            )
            .ToString();

    private static string Between(string source, string start, string end)
    {
        var from = source.IndexOf(start, StringComparison.Ordinal);
        var to = source.IndexOf(end, from + start.Length, StringComparison.Ordinal);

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
}
