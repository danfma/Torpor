using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

public sealed class TenantStatementSyntaxTests
{
    private static readonly SqlRenderer Renderer = new(
        PostgreSqlDialect.Instance,
        PlaceholderStyle.Positional
    );

    [Test]
    public async Task SelectByIdIncludesTenantAfterTheCompositeKey()
    {
        await Assert
            .That(Renderer.Render(Syntax().SelectById()))
            .IsEqualTo(
                "SELECT \"id\", \"line\", \"tenant\", \"version\", \"name\" FROM \"orders\" WHERE \"id\" = $1 AND \"line\" = $2 AND \"tenant\" = $3"
            );
    }

    [Test]
    public async Task CollectionSelectIncludesTenantAfterTheOwnerKey()
    {
        await Assert
            .That(Renderer.Render(Syntax().SelectByColumns(KeyColumns.Of("id"))))
            .IsEqualTo(
                "SELECT \"id\", \"line\", \"tenant\", \"version\", \"name\" FROM \"orders\" WHERE \"id\" = $1 AND \"tenant\" = $2"
            );
    }

    [Test]
    public async Task ArrayCollectionSelectIncludesTenantAfterTheOwnerKeys()
    {
        await Assert
            .That(Renderer.Render(Syntax().SelectByColumnsIn(KeyColumns.Of("id"))))
            .IsEqualTo(
                "SELECT \"id\", \"line\", \"tenant\", \"version\", \"name\" FROM \"orders\" WHERE \"id\" = ANY($1) AND \"tenant\" = $2"
            );
    }

    [Test]
    public async Task SelectByKeysIncludesTenantAfterTheKeyArray()
    {
        var shape = EntityShape.Create(
            TableName.From("orders"),
            ["id", "tenant", "name"],
            ["id"],
            null,
            "tenant",
            typeof(Guid)
        );

        await Assert
            .That(Renderer.Render(new EntityStatementSyntax(shape).SelectByKeys()))
            .IsEqualTo(
                "SELECT \"id\", \"tenant\", \"name\" FROM \"orders\" WHERE \"id\" = ANY($1) AND \"tenant\" = $2"
            );
    }

    [Test]
    public async Task SelectByKeysMatchesACompositeKeyThroughOneArrayPerColumn()
    {
        await Assert
            .That(Renderer.Render(Syntax().SelectByKeys()))
            .IsEqualTo(
                "SELECT \"id\", \"line\", \"tenant\", \"version\", \"name\" FROM \"orders\" WHERE (\"id\", \"line\") IN (SELECT * FROM unnest($1, $2)) AND \"tenant\" = $3"
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UpdateIncludesTenantAfterKeyAndOptionalVersion(bool versioned)
    {
        var expected = versioned
            ? "UPDATE \"orders\" SET \"name\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"line\" = $4 AND \"version\" = $5 AND \"tenant\" = $6"
            : "UPDATE \"orders\" SET \"name\" = $1 WHERE \"id\" = $2 AND \"line\" = $3 AND \"tenant\" = $4";

        await Assert
            .That(Renderer.Render(Syntax(versioned).Update(new ColumnSet().With(4))))
            .IsEqualTo(expected);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task DeleteIncludesTenantAfterKeyAndOptionalVersion(bool versioned)
    {
        var expected = versioned
            ? "DELETE FROM \"orders\" WHERE \"id\" = $1 AND \"line\" = $2 AND \"version\" = $3 AND \"tenant\" = $4"
            : "DELETE FROM \"orders\" WHERE \"id\" = $1 AND \"line\" = $2 AND \"tenant\" = $3";

        await Assert.That(Renderer.Render(Syntax(versioned).Delete())).IsEqualTo(expected);
    }

    [Test]
    public async Task LockedSelectByIdIncludesTenantAfterTheCompositeKeyThenTheLock()
    {
        await Assert
            .That(Renderer.Render(Syntax().SelectByIdLocked(UpdateLock.Create())))
            .IsEqualTo(
                "SELECT \"id\", \"line\", \"tenant\", \"version\", \"name\" FROM \"orders\" WHERE \"id\" = $1 AND \"line\" = $2 AND \"tenant\" = $3 FOR UPDATE"
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LockedRowVerificationIncludesTenantAfterKeyAndOptionalVersion(bool versioned)
    {
        var expected = versioned
            ? "SELECT \"id\", \"line\" FROM \"orders\" WHERE \"id\" = $1 AND \"line\" = $2 AND \"version\" = $3 AND \"tenant\" = $4 FOR NO KEY UPDATE"
            : "SELECT \"id\", \"line\" FROM \"orders\" WHERE \"id\" = $1 AND \"line\" = $2 AND \"tenant\" = $3 FOR NO KEY UPDATE";

        await Assert
            .That(Renderer.Render(Syntax(versioned).VerifyLockedRow(NoKeyUpdateLock.Create())))
            .IsEqualTo(expected);
    }

    [Test]
    public async Task TenantColumnCannotBeUpdated()
    {
        await Assert
            .That(() => Syntax().Update(new ColumnSet().With(2)))
            .Throws<ArgumentException>()
            .WithMessageContaining("tenant");
    }

    private static EntityStatementSyntax Syntax(bool versioned = true) =>
        new(
            EntityShape.Create(
                TableName.From("orders"),
                ["id", "line", "tenant", "version", "name"],
                ["id", "line"],
                versioned ? "version" : null,
                "tenant",
                typeof(Guid)
            )
        );
}
