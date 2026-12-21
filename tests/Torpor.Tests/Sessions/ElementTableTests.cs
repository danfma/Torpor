using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sessions;

public sealed class ElementTableTests
{
    private static readonly SqlRenderer Renderer = new(
        PostgreSqlDialect.Instance,
        PlaceholderStyle.Positional
    );

    [Test]
    public async Task SingleKeyScalarElementRendersSelectBatchDeleteAndInsert()
    {
        var table = new ElementTable(
            TableName.From("order_tags"),
            KeyColumns.Of("order_id"),
            [new ColumnDefinition("tag", typeof(string), isNullable: false)]
        );

        await Assert
            .That(Renderer.Render(table.SelectByOwner()))
            .IsEqualTo("SELECT \"tag\" FROM \"order_tags\" WHERE \"order_id\" = $1");

        await Assert
            .That(Renderer.Render(table.SelectByOwnersIn(keyValueTypes: null)))
            .IsEqualTo(
                "SELECT \"tag\", \"order_id\" FROM \"order_tags\" WHERE \"order_id\" = ANY($1)"
            );

        await Assert
            .That(Renderer.Render(table.DeleteByOwner()))
            .IsEqualTo("DELETE FROM \"order_tags\" WHERE \"order_id\" = $1");

        await Assert
            .That(Renderer.Render(table.Insert()))
            .IsEqualTo("INSERT INTO \"order_tags\" (\"order_id\", \"tag\") VALUES ($1, $2)");
    }

    [Test]
    public async Task CompositeKeyWithNativeEnumCastAndTenantColumnRendersExpectedSql()
    {
        var table = new ElementTable(
            TableName.From("billing", "order_allocations"),
            KeyColumns.Of(["region", "order_id"]),
            [
                new ColumnDefinition("account_code", typeof(string), isNullable: false),
                new ColumnDefinition("note", typeof(string), isNullable: true),
            ],
            tenantColumn: "tenant_id"
        );

        DatabaseTypeName?[] keyTypes = [DatabaseTypeName.From("billing", "region_code"), null];

        await Assert
            .That(Renderer.Render(table.SelectByOwner()))
            .IsEqualTo(
                "SELECT \"account_code\", \"note\" FROM \"billing\".\"order_allocations\" "
                    + "WHERE \"region\" = $1 AND \"order_id\" = $2 AND \"tenant_id\" = $3"
            );

        await Assert
            .That(Renderer.Render(table.SelectByOwnersIn(keyTypes)))
            .IsEqualTo(
                "SELECT \"account_code\", \"note\", \"region\", \"order_id\" FROM \"billing\".\"order_allocations\" "
                    + "WHERE (\"region\", \"order_id\") IN (SELECT \"v\".\"c0\"::\"billing\".\"region_code\", \"v\".\"c1\" FROM unnest($1, $2) AS \"v\"(\"c0\", \"c1\")) AND \"tenant_id\" = $3"
            );

        await Assert
            .That(Renderer.Render(table.DeleteByOwner()))
            .IsEqualTo(
                "DELETE FROM \"billing\".\"order_allocations\" "
                    + "WHERE \"region\" = $1 AND \"order_id\" = $2 AND \"tenant_id\" = $3"
            );

        await Assert
            .That(Renderer.Render(table.Insert()))
            .IsEqualTo(
                "INSERT INTO \"billing\".\"order_allocations\" (\"region\", \"order_id\", \"tenant_id\", \"account_code\", \"note\") VALUES ($1, $2, $3, $4, $5)"
            );
    }

    [Test]
    public async Task RejectsEmptyColumnsOrCollidingNames()
    {
        await Assert
            .That(() => new ElementTable(TableName.From("t"), KeyColumns.Of("owner_id"), []))
            .Throws<ArgumentException>();

        await Assert
            .That(() =>
                new ElementTable(
                    TableName.From("t"),
                    KeyColumns.Of("owner_id"),
                    [new ColumnDefinition("owner_id", typeof(int), isNullable: false)]
                )
            )
            .Throws<ArgumentException>();

        await Assert
            .That(() =>
                new ElementTable(
                    TableName.From("t"),
                    KeyColumns.Of("owner_id"),
                    [new ColumnDefinition("tag", typeof(string), isNullable: false)],
                    tenantColumn: "tag"
                )
            )
            .Throws<ArgumentException>();
    }
}
