using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;
using Torpor.Tests.Sessions.SchemaModelFixtures;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The keys, foreign keys and indexes of the expected tables (ADR-0040, Decision 4), over
/// hand-declared mappings. Each test names its own entity types.
/// </summary>
public sealed class SchemaModelTests
{
    [Test]
    public async Task AGlobalTargetIsReferencedWithoutATenantAndATenantTargetWithIt()
    {
        Declare<Currency>("currencies");
        Declare<Team>("teams", ["id", "tenant_id"], tenant: "tenant_id");

        Declare<Account>(
            "accounts",
            ["id", "org_id", "currency_id", "team_id"],
            tenant: "org_id",
            associations: EntityAssociations.Create([
                ManyToOneEdge.KeyOnly(typeof(Currency), "currency_id"),
                ManyToOneEdge.KeyOnly(typeof(Team), "team_id"),
            ])
        );

        var catalog = Compile(Register<Currency>, Register<Team>, Register<Account>);

        await Matches(catalog, "currencies", "pk currencies_pkey (id)");

        await Matches(
            catalog,
            "accounts",
            "pk accounts_pkey (org_id, id)",
            "fk accounts_currency_id_fkey (currency_id) -> currencies (id)",
            "fk accounts_org_id_team_id_fkey (org_id, team_id) -> teams (tenant_id, id)"
        );
    }

    [Test]
    public async Task ACompositeKeyIsThePrimaryKeyAndTheTargetOfACompositeForeignKey()
    {
        Declare<Bin>("bins", ["warehouse_id", "code"], ["warehouse_id", "code"]);

        Declare<Pick>(
            "picks",
            ["id", "bin_warehouse", "bin_code"],
            associations: EntityAssociations.Create([
                ManyToOneEdge.KeyOnly(typeof(Bin), KeyColumns.Of("bin_warehouse", "bin_code")),
            ])
        );

        var catalog = Compile(Register<Bin>, Register<Pick>);

        await Matches(catalog, "bins", "pk bins_pkey (warehouse_id, code)");

        await Matches(
            catalog,
            "picks",
            "pk picks_pkey (id)",
            "fk picks_bin_warehouse_bin_code_fkey (bin_warehouse, bin_code) -> bins (warehouse_id, code)"
        );
    }

    [Test]
    public async Task AKeyOwningCollectionGivesItsChildAForeignKeyAndAnIndex()
    {
        Declare<Crate>(
            "crates",
            ["id", "tenant_id"],
            tenant: "tenant_id",
            associations: Collections(Collection<Crate, Slot>("crate_id", ownsKey: true))
        );

        Declare<Slot>("slots", ["id", "org_id"], tenant: "org_id");

        var catalog = Compile(Register<Crate>, Register<Slot>);

        await Matches(
            catalog,
            "slots",
            "pk slots_pkey (org_id, id)",
            "fk slots_org_id_crate_id_fkey (org_id, crate_id) -> crates (tenant_id, id)",
            "ix slots_org_id_crate_id_idx (org_id, crate_id)"
        );

        await Matches(catalog, "crates", "pk crates_pkey (tenant_id, id)");
    }

    [Test]
    public async Task AnInverseCollectionAddsOnlyTheIndexOfTheForeignKeyOfItsChild()
    {
        Declare<Invoice>(
            "invoices",
            associations: Collections(Collection<Invoice, Charge>("invoice_id", ownsKey: false))
        );

        Declare<Charge>(
            "charges",
            ["id", "invoice_id"],
            associations: References<Invoice>("invoice_id")
        );

        var catalog = Compile(Register<Invoice>, Register<Charge>);

        await Matches(
            catalog,
            "charges",
            "pk charges_pkey (id)",
            "fk charges_invoice_id_fkey (invoice_id) -> invoices (id)",
            "ix charges_invoice_id_idx (invoice_id)"
        );
    }

    [Test]
    public async Task AKeyOwningCollectionOfAGlobalChildOfATenantOwnerHasNoForeignKey()
    {
        Declare<Silo>(
            "silos",
            ["id", "tenant_id"],
            tenant: "tenant_id",
            associations: Collections(Collection<Silo, Grain>("silo_id", ownsKey: true))
        );

        Declare<Grain>("grains");

        var catalog = Compile(Register<Silo>, Register<Grain>);

        await Matches(catalog, "grains", "pk grains_pkey (id)", "ix grains_silo_id_idx (silo_id)");
    }

    [Test]
    public async Task AnElementTableOfATenantOwnerHasNoPrimaryKey()
    {
        Declare<Album>(
            "albums",
            ["id", "tenant_id"],
            tenant: "tenant_id",
            associations: Elements<Album>("album_tags", "album_id")
        );

        var catalog = Compile(Register<Album>);

        await Matches(
            catalog,
            "album_tags",
            "fk album_tags_tenant_id_album_id_fkey (tenant_id, album_id) -> albums (tenant_id, id)",
            "ix album_tags_tenant_id_album_id_idx (tenant_id, album_id)"
        );
    }

    [Test]
    public async Task AnElementTableReferencesItsOwnerWithItsOwnTenantColumn()
    {
        Declare<Atlas>(
            "atlases",
            ["id", "tenant_id"],
            tenant: "tenant_id",
            associations: Elements<Atlas>("atlas_tags", "atlas_id", tenantColumn: "org_id")
        );

        var catalog = Compile(Register<Atlas>);

        await Matches(
            catalog,
            "atlas_tags",
            "fk atlas_tags_org_id_atlas_id_fkey (org_id, atlas_id) -> atlases (tenant_id, id)",
            "ix atlas_tags_org_id_atlas_id_idx (org_id, atlas_id)"
        );
    }

    [Test]
    public async Task AnElementTableOfAGlobalOwnerHasNoTenant()
    {
        Declare<Film>("films", associations: Elements<Film>("film_tags", "film_id"));

        var catalog = Compile(Register<Film>);

        await Matches(
            catalog,
            "film_tags",
            "fk film_tags_film_id_fkey (film_id) -> films (id)",
            "ix film_tags_film_id_idx (film_id)"
        );
    }

    [Test]
    public async Task ASharedTableHasOneKeyAndEachIdenticalForeignKeyAndIndexOnce()
    {
        Declare<Country>(
            "countries",
            associations: Collections(
                Collection<Country, Reader>("country_id", ownsKey: false),
                Collection<Country, Writer>("country_id", ownsKey: false)
            )
        );

        Declare<Reader>(
            "people",
            ["id", "country_id"],
            associations: References<Country>("country_id")
        );

        Declare<Writer>(
            "people",
            ["id", "country_id"],
            associations: References<Country>("country_id")
        );

        var catalog = Compile(Register<Country>, Register<Reader>, Register<Writer>);

        await Matches(
            catalog,
            "people",
            "pk people_pkey (id)",
            "fk people_country_id_fkey (country_id) -> countries (id)",
            "ix people_country_id_idx (country_id)"
        );
    }

    [Test]
    public async Task TheKeyOfASharedTableIsThatOfTheFirstEntityByNameNotByRegistration()
    {
        Declare<Alpha>("shared", ["id", "code"], ["id"]);
        Declare<Beta>("shared", ["id", "code"], ["code"]);

        // Beta takes its slot first, so the catalog lists it first.
        var catalog = Compile(Register<Beta>, Register<Alpha>);

        await Matches(catalog, "shared", "pk shared_pkey (id)");
    }

    [Test]
    public async Task AnIndexThatThePrimaryKeyStartsWithIsSkipped()
    {
        Declare<Order>(
            "orders",
            ["id", "tenant_id"],
            tenant: "tenant_id",
            associations: Collections(Collection<Order, Line>("order_id", ownsKey: false))
        );

        Declare<Line>(
            "lines",
            ["order_id", "number", "tenant_id"],
            ["order_id", "number"],
            tenant: "tenant_id",
            associations: References<Order>("order_id")
        );

        var catalog = Compile(Register<Order>, Register<Line>);

        await Matches(
            catalog,
            "lines",
            "pk lines_pkey (tenant_id, order_id, number)",
            "fk lines_tenant_id_order_id_fkey (tenant_id, order_id) -> orders (tenant_id, id)"
        );
    }

    [Test]
    public async Task AnIndexWhoseColumnsThePrimaryKeyHoldsInAnotherOrderIsKept()
    {
        Declare<Parade>(
            "parades",
            associations: Collections(Collection<Parade, Float>("parade_id", ownsKey: false))
        );

        Declare<Float>(
            "floats",
            ["number", "parade_id"],
            ["number", "parade_id"],
            associations: References<Parade>("parade_id")
        );

        var catalog = Compile(Register<Parade>, Register<Float>);

        await Matches(
            catalog,
            "floats",
            "pk floats_pkey (number, parade_id)",
            "fk floats_parade_id_fkey (parade_id) -> parades (id)",
            "ix floats_parade_id_idx (parade_id)"
        );
    }

    private static async Task Matches(
        CompiledCatalog catalog,
        string table,
        params string[] expected
    )
    {
        var found = catalog.ExpectedTables().Single(candidate => candidate.Table.Name == table);

        await Assert.That(Described(found)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    private static List<string> Described(ExpectedTable table)
    {
        var lines = new List<string>();

        if (table.PrimaryKey is { } key)
        {
            lines.Add($"pk {key.Name} ({Listed(key.Columns)})");
        }

        lines.AddRange(
            table.ForeignKeys.Select(foreign =>
                $"fk {foreign.Name} ({Listed(foreign.Columns)}) -> {foreign.Target} ({Listed(foreign.TargetColumns)})"
            )
        );

        lines.AddRange(table.Indexes.Select(index => $"ix {index.Name} ({Listed(index.Columns)})"));

        return lines;
    }

    private static string Listed(KeyColumns columns) => string.Join(", ", columns.Names.ToArray());

    private static void Declare<TEntity>(
        string table,
        string[]? columns = null,
        string[]? key = null,
        string? tenant = null,
        EntityAssociations? associations = null
    )
    {
        Declared<TEntity>.Table = table;
        Declared<TEntity>.Columns = columns ?? ["id"];
        Declared<TEntity>.Key = key ?? ["id"];
        Declared<TEntity>.Tenant = tenant;
        Declared<TEntity>.Associations = associations ?? EntityAssociations.None;
    }

    private static void Register<TEntity>(MappingCatalog catalog)
        where TEntity : class, new() =>
        catalog.Add<DeclaredPersistence<TEntity>, TEntity, int, DeclaredSnapshot>();

    private static CompiledCatalog Compile(params Action<MappingCatalog>[] registrations)
    {
        var catalog = new MappingCatalog();

        foreach (var register in registrations)
        {
            register(catalog);
        }

        return CompiledCatalog.Compile(
            catalog,
            new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), new NoopDataSource())
        );
    }

    private static EntityAssociations References<TTarget>(string column) =>
        EntityAssociations.Create([ManyToOneEdge.KeyOnly(typeof(TTarget), column)]);

    private static EntityAssociations Collections(params OneToManyEdge[] edges) =>
        EntityAssociations.Create([], edges);

    private static OneToManyEdge Collection<TOwner, TChild>(string column, bool ownsKey)
        where TOwner : class
        where TChild : class =>
        new(
            typeof(TChild),
            column,
            ownsKey ? Cascade.All | Cascade.DeleteOrphans : Cascade.None,
            "_members",
            BatchSize.One,
            CollectionFieldReader.For<TOwner, TChild>(static _ => new List<TChild>()),
            OwnsKey: ownsKey
        );

    private static EntityAssociations Elements<TOwner>(
        string table,
        string column,
        string? tenantColumn = null
    )
        where TOwner : class =>
        EntityAssociations.Create(
            [],
            [],
            [
                new ElementCollectionEdge<TOwner, string>(
                    TableName.From(table),
                    KeyColumns.Of(column),
                    [new ColumnDefinition("tag", typeof(string), isNullable: false)],
                    "_tags",
                    BatchSize.One,
                    static _ => [],
                    static (reader, ordinals) => reader.GetString(ordinals[0]),
                    static (value, sink) => sink.Add(value),
                    tenantColumn: tenantColumn
                ),
            ]
        );

    private sealed class Currency;

    private sealed class Account;

    private sealed class Bin;

    private sealed class Pick;

    private sealed class Crate;

    private sealed class Slot;

    private sealed class Invoice;

    private sealed class Charge;

    private sealed class Silo;

    private sealed class Grain;

    private sealed class Album;

    private sealed class Film;

    private sealed class Atlas;

    private sealed class Country;

    private sealed class Reader;

    private sealed class Writer;

    private sealed class Alpha;

    private sealed class Beta;

    private sealed class Order;

    private sealed class Line;

    private sealed class Parade;

    private sealed class Float;

    private sealed class Team;
}
