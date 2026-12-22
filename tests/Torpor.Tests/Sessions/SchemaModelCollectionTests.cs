using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using static Torpor.Tests.Sessions.SchemaModelFixtures.DeclaredSchema;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The foreign keys and indexes that collections and element tables imply (ADR-0040, Decision 4),
/// over hand-declared mappings. Each test names its own entity types.
/// </summary>
public sealed class SchemaModelCollectionTests
{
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
    public async Task ACompositeKeyOwningCollectionKeysAndIndexesTheColumnItSharesWithItsChild()
    {
        Declare<Hangar>(
            "hangars",
            ["region", "code"],
            ["region", "code"],
            associations: Collections(
                Collection<Hangar, Stall>(KeyColumns.Of("region", "hangar_code"), ownsKey: true)
            )
        );

        // "region" is a leaf of the child's key, which the collection shares (ADR-0026).
        Declare<Stall>("stalls", ["region", "number"], ["region", "number"]);

        var catalog = Compile(Register<Hangar>, Register<Stall>);

        await Matches(
            catalog,
            "stalls",
            "pk stalls_pkey (region, number)",
            "fk stalls_region_hangar_code_fkey (region, hangar_code) -> hangars (region, code)",
            "ix stalls_region_hangar_code_idx (region, hangar_code)"
        );
    }

    [Test]
    public async Task AnElementTableOfACompositeKeyReferencesAndIndexesEveryColumnOfIt()
    {
        Declare<Shelf>(
            "shelves",
            ["region", "code"],
            ["region", "code"],
            associations: Elements<Shelf>("shelf_tags", KeyColumns.Of("shelf_region", "shelf_code"))
        );

        var catalog = Compile(Register<Shelf>);

        await Matches(
            catalog,
            "shelf_tags",
            "fk shelf_tags_shelf_region_shelf_code_fkey (shelf_region, shelf_code) -> shelves (region, code)",
            "ix shelf_tags_shelf_region_shelf_code_idx (shelf_region, shelf_code)"
        );
    }

    private sealed class Crate;

    private sealed class Slot;

    private sealed class Invoice;

    private sealed class Charge;

    private sealed class Silo;

    private sealed class Grain;

    private sealed class Album;

    private sealed class Film;

    private sealed class Atlas;

    private sealed class Hangar;

    private sealed class Stall;

    private sealed class Shelf;
}
