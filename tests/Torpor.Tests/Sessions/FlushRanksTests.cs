using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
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
        Shapes<Publisher>.Value = EntityShape.Create("publishers", ["id"], ["id"]);
        Shapes<Imprint>.Value = Shape("imprints", typeof(Publisher));
        Shapes<Book>.Value = Shape("books", typeof(Imprint));

        var catalog = new MappingCatalog();

        // Registered child first, so the rank cannot come from registration order.
        catalog.Add<Persistence<Book>, Book, int, Snapshot>();
        catalog.Add<Persistence<Publisher>, Publisher, int, Snapshot>();
        catalog.Add<Persistence<Imprint>, Imprint, int, Snapshot>();

        var compiled = Compile(catalog);

        await Assert.That(compiled.CreateTracker<Publisher, int>().FlushRank).IsEqualTo(0);
        await Assert.That(compiled.CreateTracker<Imprint, int>().FlushRank).IsEqualTo(1);
        await Assert.That(compiled.CreateTracker<Book, int>().FlushRank).IsEqualTo(2);
    }

    [Test]
    public async Task ATypeRanksPastTheDeepestOfSeveralTargets()
    {
        Shapes<Region>.Value = EntityShape.Create("regions", ["id"], ["id"]);
        Shapes<Country>.Value = Shape("countries", typeof(Region));
        Shapes<Address>.Value = Shape("addresses", typeof(Region), typeof(Country));

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Region>, Region, int, Snapshot>();
        catalog.Add<Persistence<Country>, Country, int, Snapshot>();
        catalog.Add<Persistence<Address>, Address, int, Snapshot>();

        await Assert.That(Compile(catalog).CreateTracker<Address, int>().FlushRank).IsEqualTo(2);
    }

    [Test]
    public async Task ASelfReferenceFailsTheBuildNamingTheType()
    {
        Shapes<Category>.Value = Shape("categories", typeof(Category));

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
        Shapes<Left>.Value = Shape("lefts", typeof(Right));
        Shapes<Right>.Value = Shape("rights", typeof(Left));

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
    public async Task AnUnmappedTargetFailsTheBuildNamingBothTypes()
    {
        Shapes<Orphan>.Value = Shape("orphans", typeof(Missing));

        var catalog = new MappingCatalog();

        catalog.Add<Persistence<Orphan>, Orphan, int, Snapshot>();

        await Assert
            .That(() => Compile(catalog))
            .Throws<InvalidOperationException>()
            .WithMessageContaining(nameof(Orphan))
            .And.WithMessageContaining(nameof(Missing));
    }

    private static EntityShape Shape(string table, params Type[] targets)
    {
        var columns = new string[targets.Length + 1];
        var references = new EntityReference[targets.Length];

        columns[0] = "id";

        for (var index = 0; index < targets.Length; index++)
        {
            columns[index + 1] = "target" + index;
            references[index] = new EntityReference(targets[index], index + 1, false);
        }

        return EntityShape.Create(table, columns, ["id"], references);
    }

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

    private sealed class Orphan;

    private sealed class Missing;

    private readonly record struct Snapshot;

    /// <summary>Each test names its own entity types, so these statics are never shared between tests.</summary>
    private static class Shapes<TEntity>
    {
        public static EntityShape Value { get; set; } = null!;
    }

    private sealed class Persistence<TEntity> : IEntityPersistence<TEntity, int, Snapshot>
        where TEntity : class, new()
    {
        public static EntityShape Shape => Shapes<TEntity>.Value;

        public static int ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => 0;

        public static TEntity Hydrate<TColumns>(DbDataReader reader, TColumns columns, int id)
            where TColumns : struct, IColumnMap => new();

        public static Snapshot Capture(TEntity entity) => default;

        public static int IdOf(TEntity entity) => 0;

        public static ColumnSet Changes(TEntity entity, in Snapshot snapshot) => default;

        public static void BindId(int id, ParameterSink sink) { }

        public static void BindInsert(TEntity entity, ParameterSink sink) { }

        public static void BindUpdate(TEntity entity, ColumnSet changes, ParameterSink sink) { }

        public static void Verify() { }
    }
}
