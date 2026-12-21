using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;
using TUnit.Assertions.Enums;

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
    public async Task KeepsOneLockedSelectTextPerLockNode()
    {
        var statements = NewStatements();

        const string Select =
            "SELECT \"id\", \"a\", \"b\", \"c\", \"d\", \"e\", \"f\", \"g\" FROM \"widgets\" WHERE \"id\" = $1";

        var update = statements.SelectByIdLocked(UpdateLock.Create());
        var noKey = statements.SelectByIdLocked(NoKeyUpdateLock.Create());
        var noWait = statements.SelectByIdLocked(UpdateLockNoWait.Create());

        await Assert.That(update).IsEqualTo(Select + " FOR UPDATE");
        await Assert.That(noKey).IsEqualTo(Select + " FOR NO KEY UPDATE");
        await Assert.That(noWait).IsEqualTo(Select + " FOR UPDATE NOWAIT");

        await Assert
            .That(ReferenceEquals(update, statements.SelectByIdLocked(UpdateLock.Create())))
            .IsTrue();

        await Assert
            .That(ReferenceEquals(noKey, statements.SelectByIdLocked(NoKeyUpdateLock.Create())))
            .IsTrue();
    }

    [Test]
    public async Task KeepsOneLockVerificationTextPerLockNode()
    {
        var statements = NewStatements();

        const string Verify = "SELECT \"id\" FROM \"widgets\" WHERE \"id\" = $1";

        var update = statements.VerifyLockedRow(UpdateLock.Create());
        var noKey = statements.VerifyLockedRow(NoKeyUpdateLock.Create());
        var noWait = statements.VerifyLockedRow(UpdateLockNoWait.Create());

        await Assert.That(update).IsEqualTo(Verify + " FOR UPDATE");
        await Assert.That(noKey).IsEqualTo(Verify + " FOR NO KEY UPDATE");
        await Assert.That(noWait).IsEqualTo(Verify + " FOR UPDATE NOWAIT");

        await Assert
            .That(ReferenceEquals(update, statements.VerifyLockedRow(UpdateLock.Create())))
            .IsTrue();

        await Assert
            .That(ReferenceEquals(noWait, statements.VerifyLockedRow(UpdateLockNoWait.Create())))
            .IsTrue();
    }

    [Test]
    public async Task RendersColumnArrayUpdateForSingleCompositeVersionedTenantTypedAndCollidingColumns()
    {
        var unversioned = new EntityStatements(
            EntityShape.Create(TableName.From("items"), ["id", "name"], ["id"]),
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional,
            columnDefinitions:
            [
                new ColumnDefinition("id", typeof(int), isNullable: false),
                new ColumnDefinition("name", typeof(string), isNullable: false),
            ]
        );

        await Assert.That(unversioned.SupportsColumnArrayUpdate).IsTrue();
        await Assert
            .That(unversioned.ColumnArrayFullUpdate)
            .IsEqualTo(
                "UPDATE \"items\" AS \"t\" SET \"name\" = \"v\".\"c0\" "
                    + "FROM unnest($1, $2) WITH ORDINALITY AS \"v\"(\"c0\", \"c1\", \"ord\") "
                    + "WHERE \"t\".\"id\" = \"v\".\"c1\" RETURNING \"v\".\"ord\""
            );

        var compositeVersionedTenant = new EntityStatements(
            EntityShape.Create(
                TableName.From("billing", "docs"),
                ["tenant_id", "region", "seq", "payload", "status", "version"],
                ["region", "seq"],
                versionColumn: "version",
                tenantColumn: "tenant_id",
                tenantProviderType: typeof(Guid),
                versionGenerated: false,
                mutable: true
            ),
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional,
            columnDefinitions:
            [
                new ColumnDefinition("tenant_id", typeof(Guid), isNullable: false),
                new ColumnDefinition(
                    "region",
                    typeof(string),
                    isNullable: false,
                    "billing.RegionCode"
                ),
                new ColumnDefinition("seq", typeof(int), isNullable: false),
                new ColumnDefinition("payload", typeof(string), isNullable: true, "jsonb"),
                new ColumnDefinition(
                    "status",
                    typeof(string),
                    isNullable: false,
                    "billing.OrderStatus"
                ),
                new ColumnDefinition("version", typeof(int), isNullable: false),
            ]
        );

        await Assert
            .That(compositeVersionedTenant.ColumnArrayFullUpdate)
            .IsEqualTo(
                "UPDATE \"billing\".\"docs\" AS \"t\" "
                    + "SET \"payload\" = \"v\".\"c0\"::\"jsonb\", \"status\" = \"v\".\"c1\"::\"billing\".\"OrderStatus\", \"version\" = \"v\".\"c2\" "
                    + "FROM unnest($1, $2, $3, $4, $5, $6) WITH ORDINALITY AS \"v\"(\"c0\", \"c1\", \"c2\", \"c3\", \"c4\", \"c5\", \"ord\") "
                    + "WHERE \"t\".\"region\" = \"v\".\"c3\"::\"billing\".\"RegionCode\" AND \"t\".\"seq\" = \"v\".\"c4\" AND \"t\".\"version\" = \"v\".\"c5\" AND \"t\".\"tenant_id\" = $7 "
                    + "RETURNING \"v\".\"ord\""
            );

        var xminOnly = new EntityStatements(
            EntityShape.Create(
                TableName.From("stamps"),
                ["id", "xmin"],
                ["id"],
                versionColumn: "xmin",
                tenantColumn: null,
                tenantProviderType: null,
                versionGenerated: true,
                mutable: true
            ),
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional,
            columnDefinitions:
            [
                new ColumnDefinition("id", typeof(int), isNullable: false),
                new ColumnDefinition("xmin", typeof(uint), isNullable: false),
            ]
        );

        await Assert
            .That(xminOnly.ColumnArrayFullUpdate)
            .IsEqualTo(
                "UPDATE \"stamps\" AS \"t\" SET \"id\" = \"t\".\"id\" "
                    + "FROM unnest($1, $2) WITH ORDINALITY AS \"v\"(\"c0\", \"c1\", \"ord\") "
                    + "WHERE \"t\".\"id\" = \"v\".\"c0\" AND \"t\".\"xmin\" = \"v\".\"c1\" "
                    + "RETURNING \"v\".\"ord\", \"t\".\"xmin\""
            );

        var colliding = new EntityStatements(
            EntityShape.Create(TableName.From("aliases"), ["t", "v", "ord", "c0"], ["t"]),
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional,
            columnDefinitions:
            [
                new ColumnDefinition("t", typeof(int), isNullable: false),
                new ColumnDefinition("v", typeof(string), isNullable: false),
                new ColumnDefinition("ord", typeof(string), isNullable: false),
                new ColumnDefinition("c0", typeof(string), isNullable: false),
            ]
        );

        await Assert
            .That(colliding.ColumnArrayFullUpdate)
            .IsEqualTo(
                "UPDATE \"aliases\" AS \"t\" SET \"v\" = \"v\".\"c0\", \"ord\" = \"v\".\"c1\", \"c0\" = \"v\".\"c2\" "
                    + "FROM unnest($1, $2, $3, $4) WITH ORDINALITY AS \"v\"(\"c0\", \"c1\", \"c2\", \"c3\", \"ord\") "
                    + "WHERE \"t\".\"t\" = \"v\".\"c3\" RETURNING \"v\".\"ord\""
            );

        var missingDefinitions = new EntityStatements(
            EntityShape.Create(TableName.From("items"), ["id", "name"], ["id"]),
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional
        );

        await Assert.That(missingDefinitions.SupportsColumnArrayUpdate).IsFalse();
        await Assert
            .That(() => missingDefinitions.ColumnArrayFullUpdate)
            .Throws<ArgumentException>();

        var plainDialect = new LockCountingDialect();
        var unsupported = new EntityStatements(
            Shape,
            plainDialect,
            PlaceholderStyle.Positional,
            columnDefinitions:
            [
                new ColumnDefinition("id", typeof(int), isNullable: false),
                new ColumnDefinition("a", typeof(string), isNullable: false),
                new ColumnDefinition("b", typeof(string), isNullable: false),
                new ColumnDefinition("c", typeof(string), isNullable: false),
                new ColumnDefinition("d", typeof(string), isNullable: false),
                new ColumnDefinition("e", typeof(string), isNullable: false),
                new ColumnDefinition("f", typeof(string), isNullable: false),
                new ColumnDefinition("g", typeof(string), isNullable: false),
            ]
        );

        await Assert.That(unsupported.SupportsColumnArrayUpdate).IsFalse();
        await Assert.That(() => unsupported.ColumnArrayFullUpdate).Throws<NotSupportedException>();
    }

    /// <summary>An entity that is never locked renders no locked statement when its factory is built.</summary>
    [Test]
    public async Task RendersALockedStatementOnFirstUseNotWhenBuilt()
    {
        var dialect = new LockCountingDialect();

        var statements = new EntityStatements(Shape, dialect, PlaceholderStyle.Positional);

        await Assert.That(dialect.LockingSelects).IsEqualTo(0);

        statements.SelectByIdLocked(UpdateLock.Create());
        statements.SelectByIdLocked(UpdateLock.Create());

        await Assert.That(dialect.LockingSelects).IsEqualTo(1);

        statements.VerifyLockedRow(UpdateLock.Create());
        statements.VerifyLockedRow(UpdateLock.Create());

        await Assert.That(dialect.LockingSelects).IsEqualTo(2);
    }

    /// <summary>
    /// Every session of a factory shares the statements: threads released together onto a fresh
    /// instance all get the text that is kept for the lock, round after round.
    /// </summary>
    [Test]
    public async Task ThreadsThatUseALockedStatementFirstTogetherGetTheTextThatIsKept()
    {
        const int Racers = 4;

        for (var round = 0; round < 400; round++)
        {
            var statements = NewStatements();
            var texts = new string[Racers];
            using var start = new Barrier(Racers);

            var racers = Enumerable
                .Range(0, Racers)
                .Select(racer => new Thread(() =>
                {
                    start.SignalAndWait();
                    texts[racer] = statements.SelectByIdLocked(UpdateLock.Create());
                }))
                .ToArray();

            foreach (var racer in racers)
            {
                racer.Start();
            }

            foreach (var racer in racers)
            {
                racer.Join();
            }

            var kept = statements.SelectByIdLocked(UpdateLock.Create());

            await Assert.That(texts.All(text => ReferenceEquals(text, kept))).IsTrue();
        }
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

    [Test]
    public async Task TheFullUpdateSetsEveryColumnButTheKeyTheVersionAndTheTenant()
    {
        var statements = new EntityStatements(
            EntityShape.Create(
                TableName.From("widgets"),
                ["id", "a", "revision", "b", "tenant_id"],
                ["id"],
                "revision",
                "tenant_id",
                typeof(Guid)
            ),
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional
        );

        var ordinals = new List<int>();

        foreach (var ordinal in statements.UpdatableColumns)
        {
            ordinals.Add(ordinal);
        }

        await Assert.That(ordinals).IsEquivalentTo([1, 3], CollectionOrdering.Matching);

        await Assert
            .That(statements.FullUpdate)
            .IsEqualTo(
                "UPDATE \"widgets\" SET \"a\" = $1, \"b\" = $2, \"revision\" = $3 WHERE \"id\" = $4 AND \"revision\" = $5 AND \"tenant_id\" = $6"
            );
    }

    [Test]
    public async Task TheFullUpdateIsRenderedOnceAndTakesNoSlotOfTheCache()
    {
        var statements = NewStatements();

        for (var bits = 1; bits <= EntityStatements.MaxCachedUpdates; bits++)
        {
            _ = statements.Update(MaskOf(bits));
        }

        var first = statements.FullUpdate;

        await Assert
            .That(first)
            .IsEqualTo(
                "UPDATE \"widgets\" SET \"a\" = $1, \"b\" = $2, \"c\" = $3, \"d\" = $4, \"e\" = $5, \"f\" = $6, \"g\" = $7 WHERE \"id\" = $8"
            );

        await Assert.That(ReferenceEquals(first, statements.FullUpdate)).IsTrue();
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
