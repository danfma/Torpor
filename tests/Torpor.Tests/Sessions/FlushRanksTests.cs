using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The flush rank of each entity type, from the graph of references (ADR-0008, Decision 6), and the
/// guard against cycles and unmapped targets that the catalog keeps at factory build.
/// </summary>
public sealed class FlushRanksTests
{
    [Test]
    public async Task ATypeThatReferencesNothingRanksZeroAndOthersOnePastTheirDeepestTarget()
    {
        Graph<Publisher>.Associations = EntityAssociations.None;
        Graph<Imprint>.Associations = Associations(typeof(Publisher));
        Graph<Book>.Associations = Associations(typeof(Imprint));

        var catalog = new MappingCatalog();

        // Registered child first, so the rank cannot come from registration order.
        catalog.Add<Persistence<Book>, Book, int, Snapshot>();
        catalog.Add<Persistence<Publisher>, Publisher, int, Snapshot>();
        catalog.Add<Persistence<Imprint>, Imprint, int, Snapshot>();

        var compiled = Compile(catalog);

        await Assert
            .That(compiled.CreateTracker<Publisher, int>(Fakes.NoLoaderSession.Instance).FlushRank)
            .IsEqualTo(0);

        await Assert
            .That(compiled.CreateTracker<Imprint, int>(Fakes.NoLoaderSession.Instance).FlushRank)
            .IsEqualTo(1);

        await Assert
            .That(compiled.CreateTracker<Book, int>(Fakes.NoLoaderSession.Instance).FlushRank)
            .IsEqualTo(2);
    }

    [Test]
    public async Task ATypeRanksPastTheDeepestOfSeveralTargets()
    {
        Graph<Region>.Associations = EntityAssociations.None;
        Graph<Country>.Associations = Associations(typeof(Region));
        Graph<Address>.Associations = Associations(typeof(Region), typeof(Country));

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Region>, Region, int, Snapshot>();
        catalog.Add<Persistence<Country>, Country, int, Snapshot>();
        catalog.Add<Persistence<Address>, Address, int, Snapshot>();

        await Assert
            .That(
                Compile(catalog)
                    .CreateTracker<Address, int>(Fakes.NoLoaderSession.Instance)
                    .FlushRank
            )
            .IsEqualTo(2);
    }

    [Test]
    public async Task ASelfReferenceFailsTheBuildNamingTheType()
    {
        Graph<Category>.Associations = Associations(typeof(Category));

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Category>, Category, int, Snapshot>();

        await Assert
            .That(() => Compile(catalog))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("cycle")
            .And.WithMessageContaining(nameof(Category));
    }

    [Test]
    public async Task ACycleBetweenTypesFailsTheBuildNamingThePath()
    {
        Graph<Left>.Associations = Associations(typeof(Right));
        Graph<Right>.Associations = Associations(typeof(Left));

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Left>, Left, int, Snapshot>();
        catalog.Add<Persistence<Right>, Right, int, Snapshot>();

        await Assert
            .That(() => Compile(catalog))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Left")
            .And.WithMessageContaining("Right");
    }

    [Test]
    public async Task AKeyOwningCollectionRanksItsChildAboveItsOwner()
    {
        Graph<Invoice>.Associations = Owning<Invoice, InvoiceLine>();
        Graph<InvoiceLine>.Associations = EntityAssociations.None;

        var catalog = new MappingCatalog();

        // Registered child first, so the rank cannot come from registration order.
        catalog.Add<Persistence<InvoiceLine>, InvoiceLine, int, Snapshot>();
        catalog.Add<Persistence<Invoice>, Invoice, int, Snapshot>();

        var compiled = Compile(catalog);

        await Assert
            .That(compiled.CreateTracker<Invoice, int>(Fakes.NoLoaderSession.Instance).FlushRank)
            .IsEqualTo(0);

        await Assert
            .That(
                compiled.CreateTracker<InvoiceLine, int>(Fakes.NoLoaderSession.Instance).FlushRank
            )
            .IsEqualTo(1);
    }

    [Test]
    public async Task AKeyOwningCollectionThatClosesACycleThroughAReferenceFailsTheBuild()
    {
        Graph<Ledger>.Associations = EntityAssociations.Create(
            [ManyToOneEdge.KeyOnly(typeof(Posting), "posting_id")],
            [Collection<Ledger, Posting>(ownsKey: true)]
        );

        Graph<Posting>.Associations = EntityAssociations.None;

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Ledger>, Ledger, int, Snapshot>();
        catalog.Add<Persistence<Posting>, Posting, int, Snapshot>();

        await Assert
            .That(() => Compile(catalog))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("key-owning collections form a cycle")
            .And.WithMessageContaining(nameof(Ledger))
            .And.WithMessageContaining(nameof(Posting));
    }

    [Test]
    public async Task AKeyOwningCollectionOfItsOwnTypeFailsTheBuild()
    {
        Graph<Tree>.Associations = Owning<Tree, Tree>();

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Tree>, Tree, int, Snapshot>();

        await Assert
            .That(() => Compile(catalog))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("cycle")
            .And.WithMessageContaining(nameof(Tree));
    }

    [Test]
    public async Task AnUnmappedTargetFailsTheBuildNamingBothTypes()
    {
        Graph<Orphan>.Associations = Associations(typeof(Missing));

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Orphan>, Orphan, int, Snapshot>();

        await Assert
            .That(() => Compile(catalog))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(Orphan))
            .And.WithMessageContaining(nameof(Missing));
    }

    [Test]
    public async Task EntitiesMappedApartMayBeLoadedByTheSameColumnAlthoughOneDerivesTheOther()
    {
        Graph<Archive>.Associations = EntityAssociations.Create(
            [],
            [
                Collection<Archive, Document>(ownsKey: true),
                Collection<Archive, SignedDocument>(ownsKey: true),
            ]
        );

        Graph<Document>.Associations = EntityAssociations.None;
        Graph<Document>.Table = "documents";
        Graph<SignedDocument>.Associations = EntityAssociations.None;
        Graph<SignedDocument>.Table = "signed_documents";

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Archive>, Archive, int, Snapshot>();
        catalog.Add<Persistence<Document>, Document, int, Snapshot>();
        catalog.Add<Persistence<SignedDocument>, SignedDocument, int, Snapshot>();

        await Assert.That(() => Compile(catalog)).ThrowsNothing();
    }

    [Test]
    public async Task EntitiesMappedApartOnOneTableAreNotLoadedByTheSameColumnWhenOneDerivesTheOther()
    {
        Graph<Binder>.Associations = EntityAssociations.Create(
            [],
            [Collection<Binder, Memo>(ownsKey: true), Collection<Binder, SealedMemo>(ownsKey: true)]
        );

        Graph<Memo>.Associations = EntityAssociations.None;
        Graph<SealedMemo>.Associations = EntityAssociations.None;

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Binder>, Binder, int, Snapshot>();
        catalog.Add<Persistence<Memo>, Memo, int, Snapshot>();
        catalog.Add<Persistence<SealedMemo>, SealedMemo, int, Snapshot>();

        var failure = await Assert.That(() => Compile(catalog)).Throws<InvalidOperationException>();

        await Assert.That(failure!.Message).Contains("already loads 'Memo' from the table");
        await Assert.That(failure.Message).Contains("entities");
        await Assert.That(failure.Message).Contains("both would hold the same rows");
    }

    [Test]
    public async Task InverseCollectionsOfRelatedTypesOnOneTableAreRefused()
    {
        Graph<Cellar>.Associations = EntityAssociations.Create(
            [],
            [
                Collection<Cellar, Cask>(ownsKey: false),
                Collection<Cellar, SealedCask>(ownsKey: false),
            ]
        );

        Graph<Cask>.Associations = EntityAssociations.Create([
            ManyToOneEdge.KeyOnly(typeof(Cellar), "owner_id"),
        ]);

        Graph<SealedCask>.Associations = Graph<Cask>.Associations;
        Graph<Cask>.Columns = ["id", "owner_id"];
        Graph<SealedCask>.Columns = ["id", "owner_id"];

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Cellar>, Cellar, int, Snapshot>();
        catalog.Add<Persistence<Cask>, Cask, int, Snapshot>();
        catalog.Add<Persistence<SealedCask>, SealedCask, int, Snapshot>();

        await Assert
            .That(() => Compile(catalog))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("both would hold the same rows");
    }

    private static EntityAssociations Associations(params Type[] targets) =>
        EntityAssociations.Create([
            .. targets.Select(target => ManyToOneEdge.KeyOnly(target, "target_id")),
        ]);

    private static EntityAssociations Owning<TOwner, TChild>()
        where TOwner : class
        where TChild : class =>
        EntityAssociations.Create([], [Collection<TOwner, TChild>(ownsKey: true)]);

    private static OneToManyEdge Collection<TOwner, TChild>(bool ownsKey)
        where TOwner : class
        where TChild : class =>
        new(
            typeof(TChild),
            "owner_id",
            Cascade.All | Cascade.DeleteOrphans,
            "_children",
            BatchSize.One,
            CollectionFieldReader.For<TOwner, TChild>(static _ => new List<TChild>()),
            ownsKey
        );

    private static CompiledCatalog Compile(MappingCatalog catalog) =>
        CompiledCatalog.Compile(
            catalog,
            new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), new NoopDataSource())
        );

    private sealed class Publisher;

    private sealed class Imprint;

    private sealed class Book;

    private sealed class Region;

    private sealed class Country;

    private sealed class Address;

    private sealed class Category;

    private sealed class Left;

    private sealed class Right;

    private sealed class Invoice;

    private sealed class InvoiceLine;

    private sealed class Ledger;

    private sealed class Posting;

    private sealed class Tree;

    private sealed class Orphan;

    private sealed class Missing;

    private sealed class Archive;

    private class Document;

    private sealed class SignedDocument : Document;

    private sealed class Binder;

    private sealed class Cellar;

    private class Cask;

    private sealed class SealedCask : Cask;

    private class Memo;

    private sealed class SealedMemo : Memo;

    private readonly record struct Snapshot;

    /// <summary>Each test names its own entity types, so these statics are never shared between tests.</summary>
    private static class Graph<TEntity>
    {
        public static EntityAssociations Associations { get; set; } = EntityAssociations.None;

        public static string Table { get; set; } = "entities";

        public static string[] Columns { get; set; } = ["id"];
    }

    private sealed class Persistence<TEntity> : IEntityPersistence<TEntity, int, Snapshot>
        where TEntity : class, new()
    {
        public static void FillTenant(TEntity entity, Guid tenant) { }

        public static void EnsureTenant(
            TEntity entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static EntityShape Shape { get; } =
            EntityShape.Create(
                TableName.From(Graph<TEntity>.Table),
                Graph<TEntity>.Columns,
                ["id"]
            );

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
