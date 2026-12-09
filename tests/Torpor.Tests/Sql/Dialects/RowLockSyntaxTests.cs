using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Dialects;

/// <summary>
/// The exact PostgreSQL text of a select that locks its rows (ADR-0020, Decision 6): the select,
/// unchanged, then the clause of its lock node, after <c>LIMIT</c> and <c>OFFSET</c>.
/// </summary>
public sealed class RowLockSyntaxTests
{
    private static readonly ColumnReference Id = ColumnReference.Named("id");

    private static readonly ColumnReference Name = ColumnReference.Named("name");

    private static readonly ColumnReference Tenant = ColumnReference.Named("tenant_id");

    private static readonly SelectStatement ById = SelectStatement.From(
        TableName.From("jobs"),
        [Id, Name],
        Equality.Of(Id, ParameterReference.At(0))
    );

    private static readonly SelectStatement ByIdAndTenant = SelectStatement.From(
        TableName.From("jobs"),
        [Id, Name],
        Conjunction.Of([
            Equality.Of(Id, ParameterReference.At(0)),
            Equality.Of(Tenant, ParameterReference.At(1)),
        ])
    );

    private static readonly SelectStatement BySchemaQualifiedId = SelectStatement.From(
        TableName.From("work", "jobs"),
        [Id, Name],
        Equality.Of(Id, ParameterReference.At(0))
    );

    private static readonly SelectStatement Page = SelectStatement.From(
        TableName.From("jobs"),
        [Id, Name],
        Equality.Of(Name, ParameterReference.At(0)),
        [AscendingOrder.Of(Name), DescendingOrder.Of(Id)],
        ParameterReference.At(1),
        ParameterReference.At(2)
    );

    [Test]
    public async Task LocksASelectByIdWithEachClause()
    {
        const string select = "SELECT \"id\", \"name\" FROM \"jobs\" WHERE \"id\" = $1";

        await Assert
            .That(Rendered(LockingSelectStatement.Of(ById, UpdateLock.Create())))
            .IsEqualTo(select + " FOR UPDATE");

        await Assert
            .That(Rendered(LockingSelectStatement.Of(ById, UpdateLockNoWait.Create())))
            .IsEqualTo(select + " FOR UPDATE NOWAIT");

        await Assert
            .That(Rendered(LockingSelectStatement.Of(ById, NoKeyUpdateLock.Create())))
            .IsEqualTo(select + " FOR NO KEY UPDATE");
    }

    [Test]
    public async Task LocksASelectByIdAndTenantWithEachClause()
    {
        const string select =
            "SELECT \"id\", \"name\" FROM \"jobs\" WHERE \"id\" = $1 AND \"tenant_id\" = $2";

        await Assert
            .That(Rendered(LockingSelectStatement.Of(ByIdAndTenant, UpdateLock.Create())))
            .IsEqualTo(select + " FOR UPDATE");

        await Assert
            .That(Rendered(LockingSelectStatement.Of(ByIdAndTenant, UpdateLockNoWait.Create())))
            .IsEqualTo(select + " FOR UPDATE NOWAIT");

        await Assert
            .That(Rendered(LockingSelectStatement.Of(ByIdAndTenant, NoKeyUpdateLock.Create())))
            .IsEqualTo(select + " FOR NO KEY UPDATE");
    }

    [Test]
    public async Task LocksASelectOfASchemaQualifiedTableWithEachClause()
    {
        const string select = "SELECT \"id\", \"name\" FROM \"work\".\"jobs\" WHERE \"id\" = $1";

        await Assert
            .That(Rendered(LockingSelectStatement.Of(BySchemaQualifiedId, UpdateLock.Create())))
            .IsEqualTo(select + " FOR UPDATE");

        await Assert
            .That(
                Rendered(LockingSelectStatement.Of(BySchemaQualifiedId, UpdateLockNoWait.Create()))
            )
            .IsEqualTo(select + " FOR UPDATE NOWAIT");

        await Assert
            .That(
                Rendered(LockingSelectStatement.Of(BySchemaQualifiedId, NoKeyUpdateLock.Create()))
            )
            .IsEqualTo(select + " FOR NO KEY UPDATE");
    }

    [Test]
    public async Task WritesEachClauseAfterTheOrderAndThePaging()
    {
        const string select =
            "SELECT \"id\", \"name\" FROM \"jobs\" WHERE \"name\" = $1 "
            + "ORDER BY \"name\" ASC, \"id\" DESC LIMIT $2 OFFSET $3";

        await Assert
            .That(Rendered(LockingSelectStatement.Of(Page, UpdateLock.Create())))
            .IsEqualTo(select + " FOR UPDATE");

        await Assert
            .That(Rendered(LockingSelectStatement.Of(Page, UpdateLockNoWait.Create())))
            .IsEqualTo(select + " FOR UPDATE NOWAIT");

        await Assert
            .That(Rendered(LockingSelectStatement.Of(Page, NoKeyUpdateLock.Create())))
            .IsEqualTo(select + " FOR NO KEY UPDATE");
    }

    [Test]
    public async Task WritesTheSelectOfALockingStatementInTheDriversPlaceholderStyle()
    {
        await Assert
            .That(
                Rendered(
                    LockingSelectStatement.Of(Page, NoKeyUpdateLock.Create()),
                    PlaceholderStyle.Named
                )
            )
            .IsEqualTo(
                "SELECT \"id\", \"name\" FROM \"jobs\" WHERE \"name\" = @p0 "
                    + "ORDER BY \"name\" ASC, \"id\" DESC LIMIT @p1 OFFSET @p2 FOR NO KEY UPDATE"
            );
    }

    [Test]
    public async Task WritesEachLockNodeAsItsClauseAlone()
    {
        await Assert.That(Rendered(UpdateLock.Create())).IsEqualTo("FOR UPDATE");
        await Assert.That(Rendered(UpdateLockNoWait.Create())).IsEqualTo("FOR UPDATE NOWAIT");
        await Assert.That(Rendered(NoKeyUpdateLock.Create())).IsEqualTo("FOR NO KEY UPDATE");
    }

    private static string Rendered(
        SqlStatement statement,
        PlaceholderStyle placeholders = PlaceholderStyle.Positional
    )
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, placeholders);

        statement.Accept(writer);

        return writer.ToString();
    }

    private static string Rendered(SqlRowLock rowLock)
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, PlaceholderStyle.Positional);

        rowLock.Accept(writer);

        return writer.ToString();
    }
}
