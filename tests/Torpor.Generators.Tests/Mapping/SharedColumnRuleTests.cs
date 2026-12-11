using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The one rule of a shared column (ADR-0026, Decisions 3 and 4), as a composite reference and a
/// key-owning collection's composite key apply it: a column is shared with a member that lends its
/// columns (a key leaf, a plain field, the version), by exact name and of the key leaf's provider
/// type; the tenant of column isolation and a reference's own column are never shared (TORP0006).
/// </summary>
public sealed class SharedColumnRuleTests
{
    private const string Domain = """
        using System;
        using System.Collections.Generic;

        namespace Shop;

        public readonly record struct DeckKey(Guid TenantId, Guid Id);
        public readonly record struct CabinKey(Guid TenantId, Guid Id);

        public sealed class Deck
        {
            private DeckKey _id;
            private Guid _tenant;
            private IList<Cabin> _cabins = new List<Cabin>();
        }

        public sealed class Cabin
        {
            private CabinKey _id;
            private Guid _tenant;
            private int _zone;
            private Guid _owner;
            private DeckKey? _deck;
        }
        """;

    private const string Leaves = """
        key.Property(k => k.TenantId).Column("tenant_id");
        key.Property(k => k.Id).Column("id");
        """;

    [Test]
    public async Task AReferenceDoesNotShareTheTenantColumn()
    {
        var (run, _) = Run(
            Deck(""),
            Cabin(
                """
                TenantId<Guid>("_tenant").Column("owner_tenant");
                ManyToOne<Deck?, DeckKey>("_deck").KeyOnly().Columns("owner_tenant", "deck_id");
                """
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).Contains("TORP0006");
    }

    [Test]
    public async Task AReferenceSharesAPlainField()
    {
        var (run, output) = Run(
            Deck(""),
            Cabin(
                """
                Field<Guid>("_owner").Column("owner_tenant");
                ManyToOne<Deck?, DeckKey>("_deck").KeyOnly().Columns("owner_tenant", "deck_id");
                """
            )
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Errors(output)).IsEmpty();
    }

    [Test]
    public async Task AKeyOwningCollectionDoesNotShareTheChildsTenantColumn()
    {
        var (run, _) = Run(
            Deck(
                """
                TenantId<Guid>("_tenant").Column("owner_tenant");
                OneToMany<Cabin>("_cabins").Key("owner_tenant", "deck_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                """
            ),
            Cabin("TenantId<Guid>(\"_tenant\").Column(\"owner_tenant\");")
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).Contains("TORP0006");
    }

    [Test]
    public async Task AKeyOwningCollectionDoesNotShareAColumnOfTheChildsReference()
    {
        var (run, _) = Run(
            Deck(
                """
                OneToMany<Cabin>("_cabins").Key("deck_tenant", "deck_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                """
            ),
            Cabin(
                """ManyToOne<Deck?, DeckKey>("_deck").KeyOnly().Columns("deck_tenant", "other_deck");"""
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();

        // The clash is decided before the second owner of the key (TORP0063) is looked for.
        await Assert.That(Ids(run)).Contains("TORP0006");
    }

    [Test]
    public async Task AKeyOwningCollectionSharesAKeyLeafOfTheChild()
    {
        var (run, output) = Run(
            Deck(
                """
                OneToMany<Cabin>("_cabins").Key("tenant_id", "deck_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                """
            ),
            Cabin("")
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Errors(output)).IsEmpty();
    }

    [Test]
    public async Task AKeyOwningCollectionSharingAColumnOfAnotherTypeIsTorp0114()
    {
        var (run, _) = Run(
            Deck(
                """
                OneToMany<Cabin>("_cabins").Key("zone", "deck_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                """
            ),
            Cabin("Field<int>(\"_zone\").Column(\"zone\");")
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).Contains("TORP0114");
    }

    private static string Deck(string body) => $$"""
        #nullable enable
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class DeckMapping : ClassMapping<Deck>
        {
            public DeckMapping()
            {
                Table("decks");
                ComponentAsId<DeckKey>("_id", key => { {{Leaves}} });
                {{body}}
            }
        }
        """;

    private static string Cabin(string body) => $$"""
        #nullable enable
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class CabinMapping : ClassMapping<Cabin>
        {
            public CabinMapping()
            {
                Table("cabins");
                ComponentAsId<CabinKey>("_id", key => { {{Leaves}} });
                {{body}}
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
        [.. run.Diagnostics.Select(diagnostic => diagnostic.Id)];

    private static List<string> Errors(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
                .Select(diagnostic => diagnostic.ToString()),
        ];
}
