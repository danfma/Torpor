using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The one rule of a shared column (ADR-0026, Decisions 3 and 4), as a composite reference and a
/// key-owning collection's composite key apply it: a column is shared only with a leaf of the
/// entity's own key, by exact name and of the key leaf's provider type. A plain field or a version
/// does not lend its column (TORP0117): an UPDATE could change it alone. The tenant of column
/// isolation and a reference's own column are never shared (TORP0006). The generated criteria and
/// accessors of a composite reference's leaves are checked against the entity's other names.
/// </summary>
public sealed class SharedColumnRuleTests
{
    private const string Domain = """
        using System;
        using System.Collections.Generic;

        namespace Shop;

        public readonly record struct DeckKey(Guid TenantId, Guid Id);
        public readonly record struct CabinKey(Guid TenantId, Guid Id);
        public readonly record struct BunkKey(int TenantId, Guid Id);
        public enum Wing { Aft, Fore }
        public readonly record struct BerthKey(Wing Wing, Guid Id);
        public readonly record struct LockerKey(Wing Wing, Guid Id);

        public sealed class Berth
        {
            private BerthKey _id;
            private IList<Locker> _lockers = new List<Locker>();
        }

        public sealed class Locker
        {
            private LockerKey _id;
            private BerthKey? _berth;
        }

        public sealed class Deck
        {
            private DeckKey _id;
            private Guid _tenant;
            private IList<Cabin> _cabins = new List<Cabin>();
            private IList<Bunk> _bunks = new List<Bunk>();
        }

        public sealed class Bunk
        {
            private BunkKey _id;
            private DeckKey? _deck;
            private CabinKey? _wrongDeck;
        }

        public sealed class Cabin
        {
            private CabinKey _id;
            private Guid _tenant;
            private int _zone;
            private Guid _owner;
            private Guid? _maybeOwner;
            private int _version;
            private uint _xmin;
            private Guid _deckId;
            private Guid _deckIdWritten;
            private int _idEq;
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
    [Arguments("Field<Guid>(\"_owner\").Column(\"lender\");")]
    [Arguments("Field<Guid?>(\"_maybeOwner\").Column(\"lender\");")]
    [Arguments("Version<int>(\"_version\").Column(\"lender\");")]
    [Arguments("Version<uint>(\"_xmin\").Column(\"xmin\").Generated(VersionGeneration.Always);")]
    public async Task AReferenceDoesNotShareAColumnThatIsNoKeyLeaf(string lender)
    {
        var (run, _) = Run(
            Deck(""),
            Cabin(
                lender
                    + $$"""
                    ManyToOne<Deck?, DeckKey>("_deck").KeyOnly().Columns("{{Lent(
                        lender
                    )}}", "deck_id");
                    """
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).Contains("TORP0117");
        await Assert.That(HasGenerated(run, "CabinMapping")).IsFalse();
    }

    [Test]
    public async Task AReferenceSharesAKeyLeaf()
    {
        var (run, output) = Run(
            Deck(""),
            Cabin(
                """ManyToOne<Deck?, DeckKey>("_deck").KeyOnly().Columns("tenant_id", "deck_id");"""
            )
        );

        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(Errors(output)).IsEmpty();
    }

    [Test]
    [Arguments("Field<Guid>(\"_owner\").Column(\"lender\");")]
    [Arguments("Version<int>(\"_version\").Column(\"lender\");")]
    [Arguments("Version<uint>(\"_xmin\").Column(\"xmin\").Generated(VersionGeneration.Always);")]
    public async Task AKeyOwningCollectionDoesNotShareAColumnThatIsNoKeyLeafOfTheChild(
        string lender
    )
    {
        var (run, _) = Run(
            Deck(
                $$"""
                OneToMany<Cabin>("_cabins").Key("{{Lent(
                    lender
                )}}", "deck_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                """
            ),
            Cabin(lender)
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(string.Join(",", Ids(run))).Contains("TORP0117");
    }

    [Test]
    public async Task ACompositeReferenceLeafWhoseCriteriaNameIsTakenIsTorp0040()
    {
        var (run, output) = Run(
            Deck(""),
            Cabin(
                """
                Field<Guid>("_deckId").Column("other_col");
                ManyToOne<Deck?, DeckKey>("_deck").KeyOnly().Columns("tenant_id", "deck_id");
                """
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).Contains("TORP0040");
        await Assert.That(Errors(output).Where(error => error.Contains("CS0102"))).IsEmpty();
    }

    [Test]
    public async Task ACompositeReferenceLeafAccessorThatIsTakenIsTorp0008()
    {
        var (run, output) = Run(
            Deck(""),
            Cabin(
                """
                Field<Guid>("_deckIdWritten").Column("other_col");
                ManyToOne<Deck?, DeckKey>("_deck").KeyOnly().Columns("tenant_id", "deck_id");
                """
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).Contains("TORP0008");
        await Assert.That(Errors(output).Where(error => error.Contains("CS0111"))).IsEmpty();
    }

    [Test]
    public async Task AReferenceKeyedByAnotherTypeThanTheCompositeKeyNamesTheKeyType()
    {
        var (run, _) = Run(
            Deck(""),
            Cabin(
                """ManyToOne<Deck?, CabinKey>("_wrongDeck").KeyOnly().Columns("tenant_id", "deck_id");"""
            )
        );

        var mismatch = run.Diagnostics.Single(diagnostic => diagnostic.Id == "TORP0029");

        await Assert
            .That(mismatch.GetMessage(System.Globalization.CultureInfo.InvariantCulture))
            .Contains("DeckKey");
    }

    [Test]
    public async Task AMemberNamedIdEqOnACompositeKeyIsTorp0040()
    {
        var (run, _) = Run(Deck(""), Cabin("Field<int>(\"_idEq\");"));

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).Contains("TORP0040");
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
    public async Task AKeyOwningCollectionSharingAKeyLeafOfAnotherTypeIsTorp0114()
    {
        var (run, _) = Run(
            Deck(
                """
                OneToMany<Bunk>("_bunks").Key("tenant_id", "deck_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                """
            ),
            Bunk
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).Contains("TORP0114");
    }

    [Test]
    public async Task AReferenceSharingAKeyLeafOfAnotherTypeIsTorp0114()
    {
        var (run, _) = Run(
            Deck(""),
            Bunk.Replace(
                "Table(\"bunks\");",
                "Table(\"bunks\"); ManyToOne<Deck?, DeckKey>(\"_deck\").KeyOnly().Columns(\"tenant_id\", \"deck_id\");"
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).Contains("TORP0114");
    }

    private const string Bunk = """
        #nullable enable
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class BunkMapping : ClassMapping<Bunk>
        {
            public BunkMapping()
            {
                Table("bunks");
                ComponentAsId<BunkKey>("_id", key =>
                {
                    key.Property(k => k.TenantId).Column("tenant_id");
                    key.Property(k => k.Id).Column("id");
                });
            }
        }
        """;

    [Test]
    [Arguments(".AsString()", true)]
    [Arguments(".AsNativeEnum(\"wing\")", false)]
    [Arguments(".AsNativeEnum(\"public.wing\")", true)]
    public async Task AReferenceSharingANativeEnumLeafNeedsTheSameDatabaseType(
        string storage,
        bool refused
    )
    {
        var (run, _) = Run(
            Berth(""),
            Locker(
                storage,
                """ManyToOne<Berth?, BerthKey>("_berth").KeyOnly().Columns("wing", "berth_id");"""
            )
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run).Contains("TORP0114")).IsEqualTo(refused);
    }

    [Test]
    [Arguments(".AsString()", true)]
    [Arguments(".AsNativeEnum(\"wing\")", false)]
    public async Task AKeyOwningCollectionSharingANativeEnumLeafNeedsTheSameDatabaseType(
        string storage,
        bool refused
    )
    {
        var (run, _) = Run(
            Berth(
                """OneToMany<Locker>("_lockers").Key("wing", "berth_id").Cascade(Cascade.All | Cascade.DeleteOrphans);"""
            ),
            Locker(storage, "")
        );

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run).Contains("TORP0114")).IsEqualTo(refused);
    }

    private static string Berth(string body) => $$"""
        #nullable enable
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class BerthMapping : ClassMapping<Berth>
        {
            public BerthMapping()
            {
                Table("berths");
                ComponentAsId<BerthKey>("_id", key =>
                {
                    key.Property(k => k.Wing).Column("wing").AsNativeEnum("wing");
                    key.Property(k => k.Id).Column("id");
                });
                {{body}}
            }
        }
        """;

    private static string Locker(string storage, string body) => $$"""
        #nullable enable
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class LockerMapping : ClassMapping<Locker>
        {
            public LockerMapping()
            {
                Table("lockers");
                ComponentAsId<LockerKey>("_id", key =>
                {
                    key.Property(k => k.Wing).Column("wing"){{storage}};
                    key.Property(k => k.Id).Column("id");
                });
                {{body}}
            }
        }
        """;

    /// <summary>The column a lender declaration maps: a generated version must be <c>xmin</c>.</summary>
    private static string Lent(string lender) => lender.Contains("xmin") ? "xmin" : "lender";

    private static bool HasGenerated(GeneratorDriverRunResult run, string mapping) =>
        run
            .Results.Single()
            .GeneratedSources.Any(source =>
                source.HintName.EndsWith(mapping + ".g.cs", System.StringComparison.Ordinal)
            );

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
