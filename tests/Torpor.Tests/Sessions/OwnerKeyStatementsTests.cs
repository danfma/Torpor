using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

/// <summary>
/// ADR-0019, Decision 2: the owner key column of a key-owning collection lives in the statements of
/// the child and nowhere else: the INSERT appends it, the array select of the collection reads it,
/// and no other statement, ordinal or column of the shape sees it.
/// </summary>
public sealed class OwnerKeyStatementsTests
{
    private static readonly EntityShape Line = EntityShape.Create(
        TableName.From("lines"),
        ["id", "amount"],
        ["id"]
    );

    private static readonly EntityShape VersionedLine = EntityShape.Create(
        TableName.From("lines"),
        ["id", "amount", "xmin"],
        ["id"],
        "xmin",
        null,
        null,
        versionGenerated: true
    );

    [Test]
    public async Task TheInsertCarriesTheOwnerKeyLastWithTheNextParameter()
    {
        var statements = StatementsOf(Line.WithOwnerKey("invoice_id"));

        await Assert
            .That(statements.Insert)
            .IsEqualTo(
                "INSERT INTO \"lines\" (\"id\", \"amount\", \"invoice_id\") VALUES ($1, $2, $3)"
            );
    }

    [Test]
    public async Task TheInsertOfAGeneratedVersionOmitsItAndStillReturnsItWithTheKeyLast()
    {
        var statements = StatementsOf(VersionedLine.WithOwnerKey("invoice_id"));

        await Assert
            .That(statements.Insert)
            .IsEqualTo(
                "INSERT INTO \"lines\" (\"id\", \"amount\", \"invoice_id\") VALUES ($1, $2, $3) RETURNING \"xmin\""
            );
    }

    [Test]
    public async Task TheInsertOfASchemaQualifiedTableCarriesTheKeyToo()
    {
        var shape = EntityShape
            .Create(TableName.From("billing", "lines"), ["id", "amount"], ["id"])
            .WithOwnerKey("invoice_id");

        await Assert
            .That(StatementsOf(shape).Insert)
            .IsEqualTo(
                "INSERT INTO \"billing\".\"lines\" (\"id\", \"amount\", \"invoice_id\") VALUES ($1, $2, $3)"
            );
    }

    [Test]
    public async Task TheArraySelectOfTheCollectionReadsTheKeyLastAndTheSingleOwnerSelectDoesNot()
    {
        var owner = new EntityStatements(
            EntityShape.Create(TableName.From("invoices"), ["id"], ["id"]),
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional,
            [new ChildSelection(Line.WithOwnerKey("invoice_id"), KeyColumns.Of("invoice_id"))]
        );

        await Assert
            .That(owner.CollectionArraySelects[0])
            .IsEqualTo(
                "SELECT \"id\", \"amount\", \"invoice_id\" FROM \"lines\" WHERE \"invoice_id\" = ANY($1)"
            );

        await Assert
            .That(owner.CollectionSelects[0])
            .IsEqualTo("SELECT \"id\", \"amount\" FROM \"lines\" WHERE \"invoice_id\" = $1");
    }

    [Test]
    public async Task UpdateDeleteAndSelectByIdNeverNameTheKey()
    {
        var statements = StatementsOf(Line.WithOwnerKey("invoice_id"));

        await Assert
            .That(statements.Update(default(ColumnSet).With(1)))
            .IsEqualTo("UPDATE \"lines\" SET \"amount\" = $1 WHERE \"id\" = $2");

        await Assert.That(statements.Delete).IsEqualTo("DELETE FROM \"lines\" WHERE \"id\" = $1");

        await Assert
            .That(statements.SelectById)
            .IsEqualTo("SELECT \"id\", \"amount\" FROM \"lines\" WHERE \"id\" = $1");
    }

    [Test]
    public async Task TheKeyIsNotAColumnOfTheShape()
    {
        var shape = Line.WithOwnerKey("invoice_id");

        await Assert.That(shape.OwnerKeyColumns).IsEqualTo(KeyColumns.Of("invoice_id"));
        await Assert.That(shape.ColumnCount).IsEqualTo(2);
        await Assert
            .That(shape.Columns.ToArray())
            .IsEquivalentTo(Line.Columns.ToArray(), CollectionOrdering.Matching);
        await Assert.That(Line.OwnerKeyColumns).IsNull();
    }

    [Test]
    [Arguments("amount")]
    [Arguments("AMOUNT")]
    public async Task AKeyThatIsAColumnOfTheShapeIsRefused(string column)
    {
        await Assert
            .That(() => Line.WithOwnerKey(column))
            .Throws<ArgumentException>()
            .WithMessageContaining("owner key column");
    }

    [Test]
    public async Task ABlankKeyAndASecondKeyAreRefused()
    {
        await Assert.That(() => Line.WithOwnerKey(" ")).Throws<ArgumentException>();

        await Assert
            .That(() => Line.WithOwnerKey("invoice_id").WithOwnerKey("quote_id"))
            .Throws<ArgumentException>()
            .WithMessageContaining("invoice_id");
    }

    private static EntityStatements StatementsOf(EntityShape shape) =>
        new(shape, PostgreSqlDialect.Instance, PlaceholderStyle.Positional);
}
