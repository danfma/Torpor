using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>ADR-0024, Decision 2: the version-only update and the update that does not check the version.</summary>
public sealed class VersionWriteStatementSyntaxTests
{
    private static readonly SqlRenderer Renderer = new(
        PostgreSqlDialect.Instance,
        PlaceholderStyle.Positional
    );

    [Test]
    public async Task TheVersionWriteLivesNextToTheColumnSetSoTheSqlNamespaceImportsNoOther()
    {
        await Assert.That(typeof(Torpor.Sql.VersionWrite).Namespace).IsEqualTo("Torpor.Sql");
    }

    [Test]
    public async Task WritesOnlyTheNextCounterVersionForAnEmptySet()
    {
        var syntax = new EntityStatementSyntax(Counter());

        // Parameters: the next version, the key, the current version.
        await Assert
            .That(Renderer.Render(syntax.Update(default, VersionWrite.Checked)))
            .IsEqualTo(
                "UPDATE \"class_groups\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3"
            );
    }

    [Test]
    public async Task WritesTheKeyToItselfAndReturnsTheGeneratedVersionForAnEmptySet()
    {
        var syntax = new EntityStatementSyntax(Generated());

        // Parameters: the key, the current version.
        await Assert
            .That(Renderer.Render(syntax.Update(default, VersionWrite.Checked)))
            .IsEqualTo(
                "UPDATE \"class_groups\" SET \"id\" = \"id\" WHERE \"id\" = $1 AND \"xmin\" = $2 RETURNING \"xmin\""
            );
    }

    [Test]
    public async Task WritesTheFirstKeyColumnToItselfForACompositeKey()
    {
        var shape = Generated(["line", "xmin", "order_id"], ["order_id", "line"]);

        await Assert
            .That(
                Renderer.Render(
                    new EntityStatementSyntax(shape).Update(default, VersionWrite.Checked)
                )
            )
            .IsEqualTo(
                "UPDATE \"class_groups\" SET \"order_id\" = \"order_id\" WHERE \"order_id\" = $1 AND \"line\" = $2 AND \"xmin\" = $3 RETURNING \"xmin\""
            );
    }

    [Test]
    public async Task AppendsTheTenantToTheCounterGuard()
    {
        var syntax = new EntityStatementSyntax(Counter(tenant: "tenant_id"));

        await Assert
            .That(Renderer.Render(syntax.Update(default, VersionWrite.Checked)))
            .IsEqualTo(
                "UPDATE \"class_groups\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3 AND \"tenant_id\" = $4"
            );
    }

    [Test]
    public async Task AppendsTheTenantToTheGeneratedGuard()
    {
        var syntax = new EntityStatementSyntax(Generated(tenant: "tenant_id"));

        await Assert
            .That(Renderer.Render(syntax.Update(default, VersionWrite.Checked)))
            .IsEqualTo(
                "UPDATE \"class_groups\" SET \"id\" = \"id\" WHERE \"id\" = $1 AND \"xmin\" = $2 AND \"tenant_id\" = $3 RETURNING \"xmin\""
            );
    }

    [Test]
    public async Task QualifiesTheTableOfTheGuardWithItsSchema()
    {
        var syntax = new EntityStatementSyntax(Counter(schema: "school"));

        await Assert
            .That(Renderer.Render(syntax.Update(default, VersionWrite.Checked)))
            .IsEqualTo(
                "UPDATE \"school\".\"class_groups\" SET \"version\" = $1 WHERE \"id\" = $2 AND \"version\" = $3"
            );
    }

    [Test]
    public async Task RejectsAnEmptySetForAnUnversionedShape()
    {
        var shape = EntityShape.Create(TableName.From("labels"), ["id", "name"], ["id"]);

        await Assert
            .That(() => new EntityStatementSyntax(shape).Update(default, VersionWrite.Checked))
            .Throws<ArgumentException>()
            .WithMessageContaining("at least one changed column");
    }

    [Test]
    public async Task SetsTheChangedColumnsOfACounterWithNoVersionAssignmentOrPredicate()
    {
        var syntax = new EntityStatementSyntax(Counter());

        // Parameters: the changed columns, the key.
        await Assert
            .That(
                Renderer.Render(
                    syntax.Update(default(ColumnSet).With(2).With(3), VersionWrite.AlreadyWritten)
                )
            )
            .IsEqualTo(
                "UPDATE \"class_groups\" SET \"name\" = $1, \"updated_at\" = $2 WHERE \"id\" = $3"
            );
    }

    [Test]
    public async Task SetsTheChangedColumnsOfAGeneratedVersionAndStillReturnsIt()
    {
        var syntax = new EntityStatementSyntax(Generated());

        await Assert
            .That(
                Renderer.Render(
                    syntax.Update(default(ColumnSet).With(2), VersionWrite.AlreadyWritten)
                )
            )
            .IsEqualTo(
                "UPDATE \"class_groups\" SET \"name\" = $1 WHERE \"id\" = $2 RETURNING \"xmin\""
            );
    }

    [Test]
    public async Task KeepsTheTenantPredicateWhenTheVersionWasAlreadyWritten()
    {
        var counter = new EntityStatementSyntax(Counter(tenant: "tenant_id"));
        var generated = new EntityStatementSyntax(Generated(tenant: "tenant_id"));
        var changed = default(ColumnSet).With(2);

        await Assert
            .That(Renderer.Render(counter.Update(changed, VersionWrite.AlreadyWritten)))
            .IsEqualTo(
                "UPDATE \"class_groups\" SET \"name\" = $1 WHERE \"id\" = $2 AND \"tenant_id\" = $3"
            );

        await Assert
            .That(Renderer.Render(generated.Update(changed, VersionWrite.AlreadyWritten)))
            .IsEqualTo(
                "UPDATE \"class_groups\" SET \"name\" = $1 WHERE \"id\" = $2 AND \"tenant_id\" = $3 RETURNING \"xmin\""
            );
    }

    [Test]
    public async Task QualifiesTheTableOfAnAlreadyWrittenUpdateWithItsSchema()
    {
        var syntax = new EntityStatementSyntax(Counter(schema: "school"));

        await Assert
            .That(
                Renderer.Render(
                    syntax.Update(default(ColumnSet).With(2), VersionWrite.AlreadyWritten)
                )
            )
            .IsEqualTo("UPDATE \"school\".\"class_groups\" SET \"name\" = $1 WHERE \"id\" = $2");
    }

    [Test]
    public async Task RejectsAnEmptySetWhenTheVersionWasAlreadyWritten()
    {
        var syntax = new EntityStatementSyntax(Counter());

        await Assert
            .That(() => syntax.Update(default, VersionWrite.AlreadyWritten))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task TheDefaultWriteChecksTheVersionAsBefore()
    {
        var syntax = new EntityStatementSyntax(Counter());
        var changed = default(ColumnSet).With(2);

        await Assert
            .That(Renderer.Render(syntax.Update(changed)))
            .IsEqualTo(Renderer.Render(syntax.Update(changed, VersionWrite.Checked)));
    }

    private static EntityShape Counter(string? tenant = null, string? schema = null) =>
        EntityShape.Create(
            schema is null
                ? TableName.From("class_groups")
                : TableName.From(schema, "class_groups"),
            tenant is null
                ? ["id", "version", "name", "updated_at"]
                : ["id", "version", "name", "updated_at", tenant],
            ["id"],
            "version",
            tenant,
            tenant is null ? null : typeof(Guid)
        );

    private static EntityShape Generated(string? tenant = null) =>
        Generated(
            tenant is null ? ["id", "xmin", "name"] : ["id", "xmin", "name", tenant],
            ["id"],
            tenant
        );

    private static EntityShape Generated(string[] columns, string[] key, string? tenant = null) =>
        EntityShape.Create(
            TableName.From("class_groups"),
            columns,
            key,
            "xmin",
            tenant,
            tenant is null ? null : typeof(Guid),
            versionGenerated: true
        );
}
