using System;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The guard the factory keeps over a hand-built catalog (ADR-0009, Decision 6): a collection must
/// load by the column of the child's many-to-one reference to the owner, and no two collections of
/// one owner may share a back-reference.
/// </summary>
public sealed partial class CollectionEdgesTests
{
    [Test]
    public async Task ACollectionThatLoadsByTheColumnOfTheChildsReferenceToTheOwnerIsAccepted()
    {
        Graph<Shelf>.Associations = Owning(Collection<Shelf, Volume>("shelf_id", "_volumes"));
        Graph<Volume>.Associations = References(typeof(Shelf), "shelf_id");
        Graph<Volume>.Columns = ["id", "shelf_id"];

        await Assert.That(() => Compile<Shelf, Volume>()).ThrowsNothing();
    }

    [Test]
    public async Task ACollectionThatLoadsByAColumnThatIsNotTheChildsReferenceToTheOwnerFails()
    {
        Graph<Cabinet>.Associations = Owning(
            Collection<Cabinet, Folder>("archived_by", "_folders")
        );

        Graph<Folder>.Associations = References(typeof(Cabinet), "cabinet_id");
        Graph<Folder>.Columns = ["id", "cabinet_id", "archived_by"];

        await Assert
            .That(() => Compile<Cabinet, Folder>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_folders")
            .And.WithMessageContaining("archived_by")
            .And.WithMessageContaining("cabinet_id");
    }

    [Test]
    public async Task ACollectionNamesWhichOfSeveralReferencesToTheOwnerItLoadsBy()
    {
        Graph<Depot>.Associations = Owning(Collection<Depot, Crate>("sender_id", "_sent"));

        Graph<Crate>.Associations = EntityAssociations.Create([
            ManyToOneEdge.KeyOnly(typeof(Depot), "receiver_id"),
            ManyToOneEdge.KeyOnly(typeof(Depot), "sender_id"),
        ]);

        Graph<Crate>.Columns = ["id", "receiver_id", "sender_id"];

        await Assert.That(() => Compile<Depot, Crate>()).ThrowsNothing();
    }

    [Test]
    public async Task TwoCollectionsOfOneOwnerOnTheSameBackReferenceFail()
    {
        Graph<Ledger>.Associations = Owning(
            Collection<Ledger, Entry>("ledger_id", "_all"),
            Collection<Ledger, Entry>("ledger_id", "_again")
        );

        Graph<Entry>.Associations = References(typeof(Ledger), "ledger_id");
        Graph<Entry>.Columns = ["id", "ledger_id"];

        await Assert
            .That(() => Compile<Ledger, Entry>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_all")
            .And.WithMessageContaining("_again");
    }

    [Test]
    public async Task AKeyOwningCollectionWhoseKeyIsNotAColumnOfTheChildIsAccepted()
    {
        Graph<Parcel>.Associations = Owning(KeyOwning<Parcel, Item>("parcel_id", "_items"));
        Graph<Item>.Columns = ["id", "weight"];

        await Assert.That(() => Compile<Parcel, Item>()).ThrowsNothing();
    }

    [Test]
    public async Task AKeyOwningCollectionWhoseKeyIsAColumnOfTheChildFailsNamingTheEdge()
    {
        Graph<Pallet>.Associations = Owning(KeyOwning<Pallet, Box>("PALLET_ID", "_boxes"));
        Graph<Box>.Columns = ["id", "pallet_id"];

        await Assert
            .That(() => Compile<Pallet, Box>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_boxes")
            .And.WithMessageContaining("PALLET_ID")
            .And.WithMessageContaining("pallet_id");
    }

    [Test]
    public async Task AKeyOwningCollectionWhoseKeyHasAnotherNumberOfColumnsThanItsOwnersKeyFails()
    {
        Graph<Barrel>.Associations = Owning(KeyOwning<Barrel, Stave>("_staves", "id", "barrel_id"));
        Graph<Stave>.Columns = ["id", "weight"];

        await Assert
            .That(() => Compile<Barrel, Stave>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_staves")
            .And.WithMessageContaining("2 column(s)")
            .And.WithMessageContaining("1 key column(s)");
    }

    [Test]
    public async Task ACompositeOwnerKeySharesAKeyColumnOfTheChild()
    {
        // A composite owner key: one owner-key column per leaf (ADR-0026).
        Graph<Vat>.Columns = ["site_id", "id"];
        Graph<Vat>.Key = ["site_id", "id"];
        Graph<Vat>.Associations = Owning(KeyOwning<Vat, Cask>("_casks", "id", "vat_id"));
        Graph<Cask>.Columns = ["id", "weight"];

        var catalog = Compile<Vat, Cask>();

        await Assert.That(catalog).IsNotNull();
    }

    [Test]
    public async Task ACompositeOwnerKeyDoesNotShareAPlainColumnOfTheChild()
    {
        // A composite owner key: one owner-key column per leaf (ADR-0026).
        Graph<Tun>.Columns = ["site_id", "id"];
        Graph<Tun>.Key = ["site_id", "id"];
        Graph<Tun>.Associations = Owning(KeyOwning<Tun, Keg>("_kegs", "weight", "tun_id"));
        Graph<Keg>.Columns = ["id", "weight"];

        await Assert
            .That(() => Compile<Tun, Keg>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_kegs")
            .And.WithMessageContaining("'weight'")
            .And.WithMessageContaining("not a leaf of its key");
    }

    [Test]
    public async Task ACompositeOwnerKeyDoesNotShareTheVersionColumnOfTheChild()
    {
        // A composite owner key: one owner-key column per leaf (ADR-0026).
        Graph<Still>.Columns = ["site_id", "id"];
        Graph<Still>.Key = ["site_id", "id"];
        Graph<Still>.Associations = Owning(
            KeyOwning<Still, Flask>("_flasks", "row_version", "still_id")
        );
        Graph<Flask>.Columns = ["id", "row_version"];
        Graph<Flask>.Version = "row_version";

        await Assert
            .That(() => Compile<Still, Flask>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_flasks")
            .And.WithMessageContaining("'row_version'")
            .And.WithMessageContaining("not a leaf of its key");
    }

    [Test]
    public async Task ACompositeOwnerKeyDoesNotShareTheGeneratedVersionColumnOfTheChild()
    {
        // A composite owner key: one owner-key column per leaf (ADR-0026).
        Graph<Cellar>.Columns = ["site_id", "id"];
        Graph<Cellar>.Key = ["site_id", "id"];
        Graph<Cellar>.Associations = Owning(
            KeyOwning<Cellar, Cask2>("_casks", "xmin", "cellar_id")
        );
        Graph<Cask2>.Columns = ["id", "xmin"];
        Graph<Cask2>.Version = "xmin";
        Graph<Cask2>.VersionGenerated = true;

        await Assert
            .That(() => Compile<Cellar, Cask2>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_casks")
            .And.WithMessageContaining("'xmin'")
            .And.WithMessageContaining("not a leaf of its key");
    }

    [Test]
    public async Task ACompositeOwnerKeyDoesNotShareTheColumnOfAReferenceOfTheChild()
    {
        // A composite owner key: one owner-key column per leaf (ADR-0026).
        Graph<Kiln>.Columns = ["site_id", "id"];
        Graph<Kiln>.Key = ["site_id", "id"];
        Graph<Kiln>.Associations = Owning(KeyOwning<Kiln, Pot>("_pots", "kiln_ref", "kiln_id"));
        Graph<Pot>.Columns = ["id", "kiln_ref"];
        Graph<Pot>.Associations = References(typeof(Glaze), "kiln_ref");

        await Assert
            .That(() => Compile<Kiln, Pot, Glaze>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_pots")
            .And.WithMessageContaining("'kiln_ref'")
            .And.WithMessageContaining("not a leaf of its key");
    }

    [Test]
    public async Task ACompositeOwnerKeyDoesNotShareTheTenantColumnOfTheChild()
    {
        // A composite owner key: one owner-key column per leaf (ADR-0026).
        Graph<Loom>.Key = ["site_id", "id"];
        Graph<Loom>.Associations = Owning(
            KeyOwning<Loom, Thread>("_threads", "tenant_id", "loom_id")
        );
        Graph<Loom>.Columns = ["site_id", "id", "tenant_id"];
        Graph<Loom>.Tenant = "tenant_id";
        Graph<Thread>.Columns = ["id", "tenant_id"];
        Graph<Thread>.Tenant = "tenant_id";

        await Assert
            .That(() => Compile<Loom, Thread>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_threads")
            .And.WithMessageContaining("not a leaf of its key");
    }

    [Test]
    public async Task ATypeNamedByTwoKeyOwningCollectionsOfTwoOwnersFailsNamingBoth()
    {
        Graph<Wagon>.Associations = Owning(KeyOwning<Wagon, Cargo>("wagon_id", "_wagonCargo"));
        Graph<Barge>.Associations = Owning(KeyOwning<Barge, Cargo>("barge_id", "_bargeCargo"));
        Graph<Cargo>.Columns = ["id"];

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Wagon>, Wagon, int, Snapshot>();
        catalog.Add<Persistence<Barge>, Barge, int, Snapshot>();
        catalog.Add<Persistence<Cargo>, Cargo, int, Snapshot>();

        await Assert
            .That(() => CompileCatalog(catalog))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_bargeCargo")
            .And.WithMessageContaining("_wagonCargo");
    }

    [Test]
    public async Task AKeyOwningChildWithAReferenceToItsOwnerFails()
    {
        Graph<Crate2>.Associations = Owning(KeyOwning<Crate2, Bottle>("crate_id", "_bottles"));
        Graph<Bottle>.Associations = References(typeof(Crate2), "crate_ref");
        Graph<Bottle>.Columns = ["id", "crate_ref"];

        await Assert
            .That(() => Compile<Crate2, Bottle>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_bottles")
            .And.WithMessageContaining("many-to-one");
    }

    [Test]
    public async Task TheOwnerKeyColumnOfEachKeyOwnedChildIsFoundBySlot()
    {
        Graph<Silo>.Associations = Owning(KeyOwning<Silo, Grain>("silo_id", "_grains"));
        Graph<Grain>.Columns = ["id"];

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Grain>, Grain, int, Snapshot>();
        catalog.Add<Persistence<Silo>, Silo, int, Snapshot>();

        var keys = CollectionEdges
            .Of(catalog.Models, HierarchyRoots.Of(catalog.Models, []))
            .OwnerKeys;

        await Assert.That(keys.Count(key => key is not null)).IsEqualTo(1);
        await Assert
            .That(keys.Single(key => key is not null)!.Columns.ToString())
            .IsEqualTo("'silo_id'");
    }

    [Test]
    [Arguments(Cascade.None)]
    [Arguments(Cascade.Persist)]
    [Arguments(Cascade.All)]
    public async Task AKeyOwningCollectionWithoutTheOwningCascadeFails(Cascade cascade)
    {
        Graph<Vault>.Associations = Owning(
            KeyOwning<Vault, Coin>("vault_id", "_coins") with
            {
                Cascade = cascade,
            }
        );

        Graph<Coin>.Columns = ["id"];

        await Assert
            .That(() => Compile<Vault, Coin>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_coins")
            .And.WithMessageContaining("DeleteOrphans");
    }

    [Test]
    public async Task OnlyTheChildOfAKeyOwningCollectionScansItsEntriesForOwnerLinksAndOnlyWhenOneIsNew()
    {
        Graph<Chest>.Associations = Owning(KeyOwning<Chest, Gem>("chest_id", "_gems"));
        Graph<Gem>.Columns = ["id"];

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Chest>, Chest, int, Snapshot>();
        catalog.Add<Persistence<Gem>, Gem, int, Snapshot>();

        var compiled = CompileCatalog(catalog);
        var gems = Concrete(compiled.CreateTracker<Gem, int>(Fakes.NoLoaderSession.Instance));
        var chests = Concrete(compiled.CreateTracker<Chest, int>(Fakes.NoLoaderSession.Instance));

        // Nothing new: a flush with nothing to write walks no entry (benchmark note 0013).
        gems.VerifyOwnerLinks();
        gems.ResetNewOwnerLinks();

        await Assert.That(gems.OwnerLinkWalks).IsEqualTo(0);

        gems.Add(new Gem());

        await Assert
            .That(() => gems.VerifyOwnerLinks())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("add it to its owner's collection");

        await Assert.That(gems.OwnerLinkWalks).IsEqualTo(1);

        chests.VerifyOwnerLinks();
        chests.ResetNewOwnerLinks();

        await Assert.That(chests.IsOwnedChild).IsFalse();
        await Assert.That(chests.OwnerLinkWalks).IsEqualTo(0);
    }

    private static EntityTracker<
        TEntity,
        int,
        Snapshot,
        Persistence<TEntity>,
        NoOwnership<TEntity>
    > Concrete<TEntity>(EntityTracker<TEntity, int> tracker)
        where TEntity : class, new() =>
        (EntityTracker<TEntity, int, Snapshot, Persistence<TEntity>, NoOwnership<TEntity>>)tracker;

    private static CompiledCatalog CompileCatalog(MappingCatalog catalog) =>
        CompiledCatalog.Compile(
            catalog,
            new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), new NoopDataSource())
        );

    private static OneToManyEdge KeyOwning<TOwner, TChild>(string column, string name)
        where TOwner : class
        where TChild : class => KeyOwning<TOwner, TChild>(name, [column]);

    private static OneToManyEdge KeyOwning<TOwner, TChild>(string name, params string[] columns)
        where TOwner : class
        where TChild : class =>
        new(
            typeof(TChild),
            KeyColumns.Of(columns),
            Cascade.All | Cascade.DeleteOrphans,
            name,
            BatchSize.One,
            CollectionFieldReader.For<TOwner, TChild>(
                static _ => new System.Collections.Generic.List<TChild>()
            ),
            OwnsKey: true
        );

    private static EntityAssociations Owning(params OneToManyEdge[] edges) =>
        EntityAssociations.Create([], edges);

    private static EntityAssociations References(Type target, string column) =>
        EntityAssociations.Create([ManyToOneEdge.KeyOnly(target, column)]);

    private static OneToManyEdge Collection<TOwner, TChild>(string column, string name)
        where TOwner : class
        where TChild : class =>
        new(
            typeof(TChild),
            column,
            Cascade.None,
            name,
            BatchSize.One,
            CollectionFieldReader.For<TOwner, TChild>(
                static _ => new System.Collections.Generic.List<TChild>()
            )
        );

    private static CompiledCatalog Compile<TOwner, TChild, TOther>()
        where TOwner : class, new()
        where TChild : class, new()
        where TOther : class, new()
    {
        var catalog = new MappingCatalog();

        catalog.Add<Persistence<TOwner>, TOwner, int, Snapshot>();
        catalog.Add<Persistence<TChild>, TChild, int, Snapshot>();
        catalog.Add<Persistence<TOther>, TOther, int, Snapshot>();

        return CompileCatalog(catalog);
    }

    private static CompiledCatalog Compile<TOwner, TChild>()
        where TOwner : class, new()
        where TChild : class, new()
    {
        var catalog = new MappingCatalog();

        catalog.Add<Persistence<TOwner>, TOwner, int, Snapshot>();
        catalog.Add<Persistence<TChild>, TChild, int, Snapshot>();

        return CompiledCatalog.Compile(
            catalog,
            new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), new NoopDataSource())
        );
    }

    private sealed class Shelf;

    private sealed class Volume;

    private sealed class Cabinet;

    private sealed class Folder;

    private sealed class Depot;

    private sealed class Crate;

    private sealed class Ledger;

    private sealed class Entry;

    private sealed class Parcel;

    private sealed class Barrel;

    private sealed class Stave;

    private sealed class Item;

    private sealed class Pallet;

    private sealed class Box;

    private sealed class Wagon;

    private sealed class Barge;

    private sealed class Cargo;

    private sealed class Crate2;

    private sealed class Bottle;

    private sealed class Silo;

    private sealed class Vault;

    private sealed class Coin;

    private sealed class Chest;

    private sealed class Gem;

    private sealed class Grain;

    private sealed class Vat;

    private sealed class Tun;

    private sealed class Keg;

    private sealed class Cellar;

    private sealed class Cask2;

    private sealed class Still;

    private sealed class Flask;

    private sealed class Cask;

    private sealed class Kiln;

    private sealed class Pot;

    private sealed class Glaze;

    private sealed class Loom;

    private sealed class Thread;

    private readonly record struct Snapshot;

    /// <summary>Each test names its own entity types, so these statics are never shared between tests.</summary>
    private static class Graph<TEntity>
    {
        public static EntityAssociations Associations { get; set; } = EntityAssociations.None;

        public static string[] Columns { get; set; } = ["id"];

        public static string[] Key { get; set; } = ["id"];

        public static string? Tenant { get; set; }

        public static string? Version { get; set; }

        public static ColumnDefinition[] Definitions { get; set; } = [];

        public static bool VersionGenerated { get; set; }

        /// <summary>Set to make the entity the root of a table-per-hierarchy.</summary>
        public static int? DiscriminatorOrdinal { get; set; }
    }

    private sealed class Persistence<TEntity> : IEntityPersistence<TEntity, int, Snapshot>
        where TEntity : class, new()
    {
        public static System.Collections.Generic.IReadOnlyList<ColumnDefinition> ColumnDefinitions =>
            Graph<TEntity>.Definitions;

        public static EntityShape Shape =>
            Graph<TEntity>.DiscriminatorOrdinal is { } discriminator
                ? EntityShape.Create(
                    TableName.From("entities"),
                    Graph<TEntity>.Columns,
                    Graph<TEntity>.Key,
                    versionColumn: null,
                    tenantColumn: null,
                    tenantProviderType: null,
                    versionGenerated: false,
                    mutable: true,
                    rootColumnCount: discriminator,
                    discriminatorOrdinal: discriminator
                )
                : EntityShape.Create(
                    TableName.From("entities"),
                    Graph<TEntity>.Columns,
                    Graph<TEntity>.Key,
                    Graph<TEntity>.Version,
                    Graph<TEntity>.Tenant,
                    Graph<TEntity>.Tenant is null ? null : typeof(Guid),
                    Graph<TEntity>.VersionGenerated
                );

        public static void FillTenant(TEntity entity, Guid tenant) { }

        public static void EnsureTenant(
            TEntity entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => 0;

        public static TEntity Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap => new();

        public static Snapshot Capture(TEntity entity) => default;

        public static int IdOf(TEntity entity) => 0;

        public static ColumnSet Changes(TEntity entity, in Snapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(TEntity entity, ParameterSink sink) { }

        public static void BindUpdate(
            TEntity entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(TEntity entity, ParameterSink sink) { }

        public static void Refresh<TColumns>(TEntity entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            TEntity entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static bool MatchesRowVersion<TColumns>(
            TEntity entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(TEntity entity) { }

        public static void AcceptGeneratedVersion(TEntity entity, uint version) { }

        public static void AcceptInsertedVersion(TEntity entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static EntityAssociations Associations => Graph<TEntity>.Associations;

        public static void AttachLoaders(
            TEntity entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(TEntity entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }
}
