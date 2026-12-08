using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Dialects;

namespace Torpor.Tests.Sessions;

public sealed class EntityStatementsTests
{
    private static readonly EntityShape Shape = EntityShape.Create(
        TableName.From("widgets"),
        ["id", "a", "b", "c", "d", "e", "f", "g"],
        ["id"]
    );

    [Test]
    public async Task RendersSelectAndInsertWhenBuilt()
    {
        var statements = NewStatements();

        await Assert.That(statements.SelectById).StartsWith("SELECT \"id\", \"a\"");
        await Assert.That(statements.Insert).StartsWith("INSERT INTO \"widgets\"");
    }

    [Test]
    public async Task QualifiesEveryStatementOfAShapeWhoseTableHasASchema()
    {
        var statements = new EntityStatements(
            EntityShape.Create(TableName.From("academic", "enrollments"), ["id", "a"], ["id"]),
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional
        );

        const string Table = "\"academic\".\"enrollments\"";

        await Assert
            .That(statements.SelectById)
            .IsEqualTo($"SELECT \"id\", \"a\" FROM {Table} WHERE \"id\" = $1");

        await Assert
            .That(statements.Insert)
            .IsEqualTo($"INSERT INTO {Table} (\"id\", \"a\") VALUES ($1, $2)");

        await Assert
            .That(statements.Update(default(ColumnSet).With(1)))
            .IsEqualTo($"UPDATE {Table} SET \"a\" = $1 WHERE \"id\" = $2");

        await Assert.That(statements.Delete).IsEqualTo($"DELETE FROM {Table} WHERE \"id\" = $1");
    }

    [Test]
    public async Task CachesEachUpdateBySetOfChangedColumns()
    {
        var statements = NewStatements();

        var first = statements.Update(default(ColumnSet).With(2));
        var second = statements.Update(default(ColumnSet).With(2));

        await Assert.That(first).IsEqualTo("UPDATE \"widgets\" SET \"b\" = $1 WHERE \"id\" = $2");
        await Assert.That(ReferenceEquals(first, second)).IsTrue();
    }

    [Test]
    public async Task RendersWithoutCachingOnceTheCacheIsFullAndNeverWidens()
    {
        var statements = NewStatements();

        // Masks 1..64 over ordinals 1..7 are distinct and fill the cache.
        for (var bits = 1; bits <= EntityStatements.MaxCachedUpdates; bits++)
        {
            _ = statements.Update(MaskOf(bits));
        }

        var beyond = MaskOf(EntityStatements.MaxCachedUpdates + 1);
        var first = statements.Update(beyond);
        var second = statements.Update(beyond);

        // 65 = ordinals 1 and 7: only those columns, rendered afresh each time.
        await Assert
            .That(first)
            .IsEqualTo("UPDATE \"widgets\" SET \"a\" = $1, \"g\" = $2 WHERE \"id\" = $3");
        await Assert.That(second).IsEqualTo(first);
        await Assert.That(ReferenceEquals(first, second)).IsFalse();
        await Assert
            .That(ReferenceEquals(statements.Update(MaskOf(3)), statements.Update(MaskOf(3))))
            .IsTrue();
    }

    private static EntityStatements NewStatements() =>
        new(Shape, PostgreSqlDialect.Instance, PlaceholderStyle.Positional);

    /// <summary>A set over ordinals 1..7, one bit of <paramref name="bits"/> per ordinal.</summary>
    private static ColumnSet MaskOf(int bits)
    {
        var mask = default(ColumnSet);

        for (var bit = 0; bit < 7; bit++)
        {
            if ((bits & (1 << bit)) != 0)
            {
                mask = mask.With(bit + 1);
            }
        }

        return mask;
    }
}
