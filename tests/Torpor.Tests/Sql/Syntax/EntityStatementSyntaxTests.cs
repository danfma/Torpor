using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

public sealed class EntityStatementSyntaxTests
{
    private static readonly EntityShape Orders = EntityShape.Create(
        TableName.From("orders"),
        ["id", "customer_id", "total", "notes"],
        ["id"]
    );

    /// <summary>A composite key whose key order (order_id, line) is not its ordinal order.</summary>
    private static readonly EntityShape OrderLines = EntityShape.Create(
        TableName.From("order_lines"),
        ["line", "qty", "order_id"],
        ["order_id", "line"]
    );

    /// <summary>A versioned table whose version column is not last.</summary>
    private static readonly EntityShape Ledgers = EntityShape.Create(
        TableName.From("ledgers"),
        ["id", "version", "name", "note"],
        ["id"],
        "version"
    );

    /// <summary>A versioned table with a composite key.</summary>
    private static readonly EntityShape Lines = EntityShape.Create(
        TableName.From("lines"),
        ["line", "revision", "order_id"],
        ["order_id", "line"],
        "revision"
    );

    private static EntityShape Generated(string[] columns, string[] key, string? tenant = null) =>
        EntityShape.Create(
            TableName.From("ledgers"),
            columns,
            key,
            "xmin",
            tenant,
            tenant is null ? null : typeof(Guid),
            versionGenerated: true
        );

    private static readonly SqlRenderer Renderer = new(
        PostgreSqlDialect.Instance,
        PlaceholderStyle.Positional
    );

    [Test]
    public async Task SelectsEveryColumnByTheKey()
    {
        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(Orders).SelectById()))
            .IsEqualTo(
                "SELECT \"id\", \"customer_id\", \"total\", \"notes\" FROM \"orders\" WHERE \"id\" = $1"
            );
    }

    [Test]
    public async Task SelectsEveryColumnByAnArrayOfColumnValues()
    {
        await Assert
            .That(
                Renderer.Render(
                    new EntityStatementSyntax(OrderLines).SelectByColumnsIn(
                        KeyColumns.Of("order_id")
                    )
                )
            )
            .IsEqualTo(
                "SELECT \"line\", \"qty\", \"order_id\" FROM \"order_lines\" WHERE \"order_id\" = ANY($1)"
            );
    }

    [Test]
    public async Task SelectsEveryColumnByAnArrayOfKeysOfASchemaQualifiedTable()
    {
        var shape = EntityShape.Create(TableName.From("sales", "orders"), ["id", "total"], ["id"]);

        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(shape).SelectByKeys()))
            .IsEqualTo("SELECT \"id\", \"total\" FROM \"sales\".\"orders\" WHERE \"id\" = ANY($1)");
    }

    [Test]
    public async Task InsertsEveryColumnInOrdinalOrder()
    {
        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(Orders).Insert()))
            .IsEqualTo(
                "INSERT INTO \"orders\" (\"id\", \"customer_id\", \"total\", \"notes\") VALUES ($1, $2, $3, $4)"
            );
    }

    [Test]
    public async Task DeletesByTheKey()
    {
        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(Orders).Delete()))
            .IsEqualTo("DELETE FROM \"orders\" WHERE \"id\" = $1");
    }

    [Test]
    public async Task DeletesByACompositeKeyInKeyOrder()
    {
        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(OrderLines).Delete()))
            .IsEqualTo("DELETE FROM \"order_lines\" WHERE \"order_id\" = $1 AND \"line\" = $2");
    }

    [Test]
    public async Task UpdatesTheChangedColumnsInOrdinalOrderThenTheKey()
    {
        var changed = new ColumnSet().With(3).With(1);

        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(Orders).Update(changed)))
            .IsEqualTo(
                "UPDATE \"orders\" SET \"customer_id\" = $1, \"notes\" = $2 WHERE \"id\" = $3"
            );
    }

    [Test]
    public async Task BuildsACompositeKeyInKeyOrderNotOrdinalOrder()
    {
        var syntax = new EntityStatementSyntax(OrderLines);

        await Assert.That(syntax.SelectById().Where).IsTypeOf<Conjunction>();

        await Assert
            .That(Renderer.Render(syntax.SelectById()))
            .IsEqualTo(
                "SELECT \"line\", \"qty\", \"order_id\" FROM \"order_lines\" WHERE \"order_id\" = $1 AND \"line\" = $2"
            );

        await Assert
            .That(Renderer.Render(syntax.Update(new ColumnSet().With(1))))
            .IsEqualTo(
                "UPDATE \"order_lines\" SET \"qty\" = $1 WHERE \"order_id\" = $2 AND \"line\" = $3"
            );
    }

    [Test]
    public async Task RejectsANonZeroKeyOrdinal()
    {
        var invoices = EntityShape.Create(
            TableName.From("invoices"),
            ["number", "id", "total"],
            ["id"]
        );

        await Assert
            .That(() => new EntityStatementSyntax(invoices).Update(new ColumnSet().With(1)))
            .Throws<ArgumentException>()
            .WithMessageContaining("key");
    }

    [Test]
    public async Task RejectsEachOrdinalOfACompositeKey()
    {
        var syntax = new EntityStatementSyntax(OrderLines);

        await Assert
            .That(() => syntax.Update(new ColumnSet().With(0)))
            .Throws<ArgumentException>()
            .WithMessageContaining("key");

        await Assert
            .That(() => syntax.Update(new ColumnSet().With(2)))
            .Throws<ArgumentException>()
            .WithMessageContaining("key");
    }

    [Test]
    public async Task RejectsANullShape()
    {
        await Assert.That(() => new EntityStatementSyntax(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task BuildsASingleKeyAsAnEquality()
    {
        await Assert
            .That(new EntityStatementSyntax(Orders).SelectById().Where)
            .IsTypeOf<Equality>();
    }

    [Test]
    public async Task UpdatesColumnsBeyondTheInlineMask()
    {
        var names = Enumerable.Range(0, 70).Select(index => $"c{index}").ToArray();
        var shape = EntityShape.Create(TableName.From("wide"), names, ["c0"]);
        var changed = new ColumnSet().With(65).With(2);

        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(shape).Update(changed)))
            .IsEqualTo("UPDATE \"wide\" SET \"c2\" = $1, \"c65\" = $2 WHERE \"c0\" = $3");
    }

    [Test]
    public async Task RejectsAnEmptyMask()
    {
        await Assert
            .That(() => new EntityStatementSyntax(Orders).Update(default))
            .Throws<ArgumentException>()
            .WithMessageContaining("at least one changed column");
    }

    [Test]
    public async Task RejectsAnOrdinalOutsideTheShape()
    {
        await Assert
            .That(() => new EntityStatementSyntax(Orders).Update(new ColumnSet().With(9)))
            .Throws<ArgumentException>()
            .WithMessageContaining("out of range");
    }

    [Test]
    public async Task RejectsAnOrdinalOutsideTheShapeBeyondTheInlineMask()
    {
        await Assert
            .That(() => new EntityStatementSyntax(Orders).Update(new ColumnSet().With(70)))
            .Throws<ArgumentException>()
            .WithMessageContaining("out of range");
    }

    [Test]
    public async Task RejectsAKeyOrdinal()
    {
        await Assert
            .That(() => new EntityStatementSyntax(Orders).Update(new ColumnSet().With(0)))
            .Throws<ArgumentException>()
            .WithMessageContaining("key");
    }

    [Test]
    public async Task RejectsAKeyOrdinalMixedWithChangedColumns()
    {
        var changed = new ColumnSet().With(1).With(0);

        await Assert
            .That(() => new EntityStatementSyntax(Orders).Update(changed))
            .Throws<ArgumentException>()
            .WithMessageContaining("key");
    }

    [Test]
    public async Task UpdatesAVersionedRowByTheKeyAndTheOldVersionSettingTheNextOne()
    {
        // Parameters: the changed columns, the new version, the key, the old version.
        await Assert
            .That(
                Renderer.Render(
                    new EntityStatementSyntax(Ledgers).Update(default(ColumnSet).With(2).With(3))
                )
            )
            .IsEqualTo(
                "UPDATE \"ledgers\" SET \"name\" = $1, \"note\" = $2, \"version\" = $3 WHERE \"id\" = $4 AND \"version\" = $5"
            );
    }

    [Test]
    public async Task DeletesAVersionedRowByTheKeyAndTheVersion()
    {
        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(Ledgers).Delete()))
            .IsEqualTo("DELETE FROM \"ledgers\" WHERE \"id\" = $1 AND \"version\" = $2");
    }

    [Test]
    public async Task ChecksTheVersionAfterACompositeKey()
    {
        var syntax = new EntityStatementSyntax(Lines);

        await Assert
            .That(Renderer.Render(syntax.Delete()))
            .IsEqualTo(
                "DELETE FROM \"lines\" WHERE \"order_id\" = $1 AND \"line\" = $2 AND \"revision\" = $3"
            );
    }

    [Test]
    public async Task InsertsAVersionedRowWithEveryColumnIncludingTheVersion()
    {
        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(Ledgers).Insert()))
            .IsEqualTo(
                "INSERT INTO \"ledgers\" (\"id\", \"version\", \"name\", \"note\") VALUES ($1, $2, $3, $4)"
            );
    }

    [Test]
    public async Task RejectsTheVersionOrdinalAmongTheChangedColumns()
    {
        var syntax = new EntityStatementSyntax(Ledgers);

        await Assert
            .That(() => syntax.Update(default(ColumnSet).With(1).With(2)))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task LeavesAnUnversionedShapeAlone()
    {
        await Assert
            .That(
                Renderer.Render(
                    new EntityStatementSyntax(Orders).Update(default(ColumnSet).With(2))
                )
            )
            .IsEqualTo("UPDATE \"orders\" SET \"total\" = $1 WHERE \"id\" = $2");
    }

    [Test]
    public async Task InsertsAGeneratedVersionOutOfTheColumnListAndReturnsIt()
    {
        var shape = Generated(["id", "xmin", "name", "note"], ["id"]);

        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(shape).Insert()))
            .IsEqualTo(
                "INSERT INTO \"ledgers\" (\"id\", \"name\", \"note\") VALUES ($1, $2, $3) RETURNING \"xmin\""
            );
    }

    [Test]
    [Arguments(0, "INSERT INTO \"ledgers\" (\"id\", \"name\") VALUES ($1, $2) RETURNING \"xmin\"")]
    [Arguments(2, "INSERT INTO \"ledgers\" (\"id\", \"name\") VALUES ($1, $2) RETURNING \"xmin\"")]
    public async Task InsertsAGeneratedVersionFirstOrLast(int position, string expected)
    {
        var shape =
            position == 0
                ? Generated(["xmin", "id", "name"], ["id"])
                : Generated(["id", "name", "xmin"], ["id"]);

        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(shape).Insert()))
            .IsEqualTo(expected);
    }

    [Test]
    public async Task UpdatesAGeneratedVersionByCheckingItAndReturningTheNewOne()
    {
        var shape = Generated(["id", "xmin", "name", "note"], ["id"]);

        // Parameters: the changed columns, the key, the current version. Nothing sets the version.
        await Assert
            .That(
                Renderer.Render(
                    new EntityStatementSyntax(shape).Update(default(ColumnSet).With(2).With(3))
                )
            )
            .IsEqualTo(
                "UPDATE \"ledgers\" SET \"name\" = $1, \"note\" = $2 WHERE \"id\" = $3 AND \"xmin\" = $4 RETURNING \"xmin\""
            );
    }

    [Test]
    public async Task UpdatesAGeneratedVersionWithACompositeKeyAndATenant()
    {
        var shape = Generated(
            ["line", "xmin", "order_id", "tenant", "name"],
            ["order_id", "line"],
            "tenant"
        );

        await Assert
            .That(
                Renderer.Render(new EntityStatementSyntax(shape).Update(default(ColumnSet).With(4)))
            )
            .IsEqualTo(
                "UPDATE \"ledgers\" SET \"name\" = $1 WHERE \"order_id\" = $2 AND \"line\" = $3 AND \"xmin\" = $4 AND \"tenant\" = $5 RETURNING \"xmin\""
            );
    }

    [Test]
    public async Task DeletesAGeneratedVersionByTheKeyAndTheVersionWithNothingReturned()
    {
        var shape = Generated(["id", "xmin", "name"], ["id"]);

        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(shape).Delete()))
            .IsEqualTo("DELETE FROM \"ledgers\" WHERE \"id\" = $1 AND \"xmin\" = $2");
    }

    [Test]
    public async Task SelectsAGeneratedVersionLikeAnyColumn()
    {
        var shape = Generated(["id", "xmin", "name"], ["id"]);

        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(shape).SelectById()))
            .IsEqualTo("SELECT \"id\", \"xmin\", \"name\" FROM \"ledgers\" WHERE \"id\" = $1");
    }

    [Test]
    public async Task SelectsEveryColumnByTheKeyAndLocksTheRowWithEachClause()
    {
        const string select =
            "SELECT \"id\", \"customer_id\", \"total\", \"notes\" FROM \"orders\" WHERE \"id\" = $1";

        var syntax = new EntityStatementSyntax(Orders);

        await Assert
            .That(Renderer.Render(syntax.SelectByIdLocked(UpdateLock.Create())))
            .IsEqualTo(select + " FOR UPDATE");

        await Assert
            .That(Renderer.Render(syntax.SelectByIdLocked(UpdateLockNoWait.Create())))
            .IsEqualTo(select + " FOR UPDATE NOWAIT");

        await Assert
            .That(Renderer.Render(syntax.SelectByIdLocked(NoKeyUpdateLock.Create())))
            .IsEqualTo(select + " FOR NO KEY UPDATE");
    }

    [Test]
    public async Task SelectsEveryColumnOfASchemaQualifiedTableByTheKeyAndLocksTheRow()
    {
        var shape = EntityShape.Create(TableName.From("sales", "orders"), ["id", "total"], ["id"]);

        await Assert
            .That(
                Renderer.Render(
                    new EntityStatementSyntax(shape).SelectByIdLocked(NoKeyUpdateLock.Create())
                )
            )
            .IsEqualTo(
                "SELECT \"id\", \"total\" FROM \"sales\".\"orders\" WHERE \"id\" = $1 FOR NO KEY UPDATE"
            );
    }

    [Test]
    public async Task VerifiesALockedUnversionedRowByTheKeyAlone()
    {
        await Assert
            .That(
                Renderer.Render(
                    new EntityStatementSyntax(Orders).VerifyLockedRow(UpdateLock.Create())
                )
            )
            .IsEqualTo("SELECT \"id\" FROM \"orders\" WHERE \"id\" = $1 FOR UPDATE");
    }

    [Test]
    public async Task VerifiesALockedRowWithACounterVersionByTheKeyAndTheVersionWithEachClause()
    {
        const string select =
            "SELECT \"id\" FROM \"ledgers\" WHERE \"id\" = $1 AND \"version\" = $2";

        var syntax = new EntityStatementSyntax(Ledgers);

        await Assert
            .That(Renderer.Render(syntax.VerifyLockedRow(UpdateLock.Create())))
            .IsEqualTo(select + " FOR UPDATE");

        await Assert
            .That(Renderer.Render(syntax.VerifyLockedRow(UpdateLockNoWait.Create())))
            .IsEqualTo(select + " FOR UPDATE NOWAIT");

        await Assert
            .That(Renderer.Render(syntax.VerifyLockedRow(NoKeyUpdateLock.Create())))
            .IsEqualTo(select + " FOR NO KEY UPDATE");
    }

    [Test]
    public async Task VerifiesALockedRowWithAGeneratedVersionByTheKeyAndTheVersionWithEachClause()
    {
        const string select = "SELECT \"id\" FROM \"ledgers\" WHERE \"id\" = $1 AND \"xmin\" = $2";

        var syntax = new EntityStatementSyntax(Generated(["id", "xmin", "name"], ["id"]));

        await Assert
            .That(Renderer.Render(syntax.VerifyLockedRow(UpdateLock.Create())))
            .IsEqualTo(select + " FOR UPDATE");

        await Assert
            .That(Renderer.Render(syntax.VerifyLockedRow(UpdateLockNoWait.Create())))
            .IsEqualTo(select + " FOR UPDATE NOWAIT");

        await Assert
            .That(Renderer.Render(syntax.VerifyLockedRow(NoKeyUpdateLock.Create())))
            .IsEqualTo(select + " FOR NO KEY UPDATE");
    }

    [Test]
    public async Task VerifiesALockedRowOfACompositeKeyBySelectingTheKeyColumnsInKeyOrder()
    {
        await Assert
            .That(
                Renderer.Render(
                    new EntityStatementSyntax(Lines).VerifyLockedRow(UpdateLock.Create())
                )
            )
            .IsEqualTo(
                "SELECT \"order_id\", \"line\" FROM \"lines\" WHERE \"order_id\" = $1 AND \"line\" = $2 AND \"revision\" = $3 FOR UPDATE"
            );
    }

    [Test]
    public async Task RejectsANullLockInTheLockedStatements()
    {
        var syntax = new EntityStatementSyntax(Orders);

        await Assert.That(() => syntax.SelectByIdLocked(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => syntax.VerifyLockedRow(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsTheGeneratedVersionOrdinalAmongTheChangedColumns()
    {
        var syntax = new EntityStatementSyntax(Generated(["id", "xmin", "name"], ["id"]));

        await Assert
            .That(() => syntax.Update(default(ColumnSet).With(1).With(2)))
            .Throws<ArgumentException>();
    }
}
