using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>SQL rendering and metadata validation for <see cref="JoinTable"/> (ADR-0035).</summary>
public sealed class JoinTableTests
{
    private static readonly SqlRenderer Positional = new(
        PostgreSqlDialect.Instance,
        PlaceholderStyle.Positional
    );

    private static readonly SqlRenderer Named = new(
        PostgreSqlDialect.Instance,
        PlaceholderStyle.Named
    );

    [Test]
    public async Task SingleKeyGlobalJoinRendersSelectBatchDeleteAndInsert()
    {
        var courses = EntityShape.Create(TableName.From("courses"), ["id", "title"], ["id"]);
        var tags = EntityShape.Create(TableName.From("tags"), ["id", "name"], ["id"]);

        var join = new JoinTable(
            TableName.From("course_tags"),
            courses,
            tags,
            KeyColumns.Of("course_id"),
            KeyColumns.Of("tag_id")
        );

        await Assert.That(join.HasSharedColumns).IsFalse();
        await Assert.That(string.Join(", ", join.GroupColumns)).IsEqualTo("__torpor_owner_0");

        await Assert
            .That(Positional.Render(join.SelectByOwner()))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"t\".\"name\" "
                    + "FROM \"tags\" AS \"t\" "
                    + "INNER JOIN \"course_tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"course_id\" = $1"
            );

        await Assert
            .That(Positional.Render(join.SelectByOwnersIn()))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"t\".\"name\", \"j\".\"course_id\" AS \"__torpor_owner_0\" "
                    + "FROM \"tags\" AS \"t\" "
                    + "INNER JOIN \"course_tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"course_id\" = ANY($1)"
            );

        await Assert
            .That(Named.Render(join.SelectByOwnersIn()))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"t\".\"name\", \"j\".\"course_id\" AS \"__torpor_owner_0\" "
                    + "FROM \"tags\" AS \"t\" "
                    + "INNER JOIN \"course_tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"course_id\" = ANY(@p0)"
            );

        await Assert
            .That(Positional.Render(join.DeleteByOwner()))
            .IsEqualTo("DELETE FROM \"course_tags\" WHERE \"course_id\" = $1");

        await Assert
            .That(Positional.Render(join.DeletePair()))
            .IsEqualTo("DELETE FROM \"course_tags\" WHERE \"course_id\" = $1 AND \"tag_id\" = $2");

        await Assert
            .That(Positional.Render(join.Insert()))
            .IsEqualTo("INSERT INTO \"course_tags\" (\"course_id\", \"tag_id\") VALUES ($1, $2)");
    }

    [Test]
    public async Task CompositeKeyWithSharedTenantLeafAndNativeEnumCastDeduplicatesWritesAndCastsUnnest()
    {
        var courses = EntityShape.Create(
            TableName.From("catalog", "courses"),
            ["tenant_id", "region", "id", "title"],
            ["tenant_id", "region", "id"]
        );
        var tags = EntityShape.Create(
            TableName.From("catalog", "tags"),
            ["tenant_id", "id", "name"],
            ["tenant_id", "id"]
        );

        ColumnDefinition[] courseDefinitions =
        [
            new("tenant_id", typeof(Guid), isNullable: false),
            new("region", typeof(string), isNullable: false, databaseType: "catalog.tenant_region"),
            new("id", typeof(Guid), isNullable: false),
            new("title", typeof(string), isNullable: false),
        ];
        ColumnDefinition[] tagDefinitions =
        [
            new("tenant_id", typeof(Guid), isNullable: false),
            new("id", typeof(Guid), isNullable: false),
            new("name", typeof(string), isNullable: false),
        ];

        var join = new JoinTable(
            TableName.From("catalog", "course_tags"),
            courses,
            tags,
            KeyColumns.Of(["tenant_id", "region", "course_id"]),
            KeyColumns.Of(["tenant_id", "tag_id"]),
            ownerDefinitions: courseDefinitions,
            targetDefinitions: tagDefinitions
        );

        await Assert.That(join.HasSharedColumns).IsTrue();
        await Assert
            .That(join.SharedOwnerIndices.ToArray())
            .IsEquivalentTo([0, -1], CollectionOrdering.Matching);
        await Assert
            .That(string.Join(", ", join.GroupColumns))
            .IsEqualTo("__torpor_owner_0, __torpor_owner_1, __torpor_owner_2");

        await Assert
            .That(Positional.Render(join.SelectByOwner()))
            .IsEqualTo(
                "SELECT \"t\".\"tenant_id\", \"t\".\"id\", \"t\".\"name\" "
                    + "FROM \"catalog\".\"tags\" AS \"t\" "
                    + "INNER JOIN \"catalog\".\"course_tags\" AS \"j\" "
                    + "ON \"j\".\"tenant_id\" = \"t\".\"tenant_id\" AND \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"tenant_id\" = $1 AND \"j\".\"region\" = $2 AND \"j\".\"course_id\" = $3"
            );

        await Assert
            .That(Positional.Render(join.SelectByOwnersIn()))
            .IsEqualTo(
                "SELECT \"t\".\"tenant_id\", \"t\".\"id\", \"t\".\"name\", "
                    + "\"j\".\"tenant_id\" AS \"__torpor_owner_0\", "
                    + "\"j\".\"region\" AS \"__torpor_owner_1\", "
                    + "\"j\".\"course_id\" AS \"__torpor_owner_2\" "
                    + "FROM \"catalog\".\"tags\" AS \"t\" "
                    + "INNER JOIN \"catalog\".\"course_tags\" AS \"j\" "
                    + "ON \"j\".\"tenant_id\" = \"t\".\"tenant_id\" AND \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE (\"j\".\"tenant_id\", \"j\".\"region\", \"j\".\"course_id\") IN ("
                    + "SELECT \"v\".\"c0\", \"v\".\"c1\"::\"catalog\".\"tenant_region\", \"v\".\"c2\" "
                    + "FROM unnest($1, $2, $3) AS \"v\"(\"c0\", \"c1\", \"c2\"))"
            );

        await Assert
            .That(Positional.Render(join.DeleteByOwner()))
            .IsEqualTo(
                "DELETE FROM \"catalog\".\"course_tags\" "
                    + "WHERE \"tenant_id\" = $1 AND \"region\" = $2 AND \"course_id\" = $3"
            );

        await Assert
            .That(Positional.Render(join.DeletePair()))
            .IsEqualTo(
                "DELETE FROM \"catalog\".\"course_tags\" "
                    + "WHERE \"tenant_id\" = $1 AND \"region\" = $2 AND \"course_id\" = $3 AND \"tag_id\" = $4"
            );

        await Assert
            .That(Positional.Render(join.Insert()))
            .IsEqualTo(
                "INSERT INTO \"catalog\".\"course_tags\" (\"tenant_id\", \"region\", \"course_id\", \"tag_id\") "
                    + "VALUES ($1, $2, $3, $4)"
            );
    }

    [Test]
    public async Task SingleColumnNativeEnumOwnerKeyDoesNotEmitCastUnnest()
    {
        var courses = EntityShape.Create(TableName.From("courses"), ["code"], ["code"]);
        var tags = EntityShape.Create(TableName.From("tags"), ["id"], ["id"]);
        ColumnDefinition[] courseDefinitions =
        [
            new("code", typeof(string), isNullable: false, databaseType: "catalog.course_code"),
        ];

        var join = new JoinTable(
            TableName.From("course_tags"),
            courses,
            tags,
            KeyColumns.Of("course_code"),
            KeyColumns.Of("tag_id"),
            ownerDefinitions: courseDefinitions
        );

        await Assert.That(join.OwnerKeyValueTypes.IsEmpty).IsTrue();
        await Assert
            .That(Positional.Render(join.SelectByOwnersIn()))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"j\".\"course_code\" AS \"__torpor_owner_0\" "
                    + "FROM \"tags\" AS \"t\" "
                    + "INNER JOIN \"course_tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"course_code\" = ANY($1)"
            );
    }

    [Test]
    public async Task DisambiguatesSyntheticGroupColumnAliasesIgnoringCase()
    {
        var courses = EntityShape.Create(
            TableName.From("courses"),
            ["region", "id"],
            ["region", "id"]
        );
        var tags = EntityShape.Create(
            TableName.From("tags"),
            ["id", "__TORPOR_OWNER_0", "__torpor_owner_0_1", "__torpor_owner_1"],
            ["id"]
        );

        var join = new JoinTable(
            TableName.From("course_tags"),
            courses,
            tags,
            KeyColumns.Of(["region", "course_id"]),
            KeyColumns.Of("tag_id")
        );

        await Assert
            .That(string.Join(", ", join.GroupColumns))
            .IsEqualTo("__torpor_owner_0_2, __torpor_owner_1_1");

        await Assert
            .That(Positional.Render(join.SelectByOwnersIn()))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"t\".\"__TORPOR_OWNER_0\", \"t\".\"__torpor_owner_0_1\", \"t\".\"__torpor_owner_1\", "
                    + "\"j\".\"region\" AS \"__torpor_owner_0_2\", \"j\".\"course_id\" AS \"__torpor_owner_1_1\" "
                    + "FROM \"tags\" AS \"t\" "
                    + "INNER JOIN \"course_tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE (\"j\".\"region\", \"j\".\"course_id\") IN ("
                    + "SELECT * FROM unnest($1, $2))"
            );
    }

    [Test]
    public async Task TenantToTenantPredicatesBothJoinAndTargetWithSameParameter()
    {
        var courses = EntityShape.Create(
            TableName.From("courses"),
            ["id", "tenant_id"],
            ["id"],
            versionColumn: null,
            tenantColumn: "tenant_id",
            tenantProviderType: typeof(Guid)
        );
        var tags = EntityShape.Create(
            TableName.From("tags"),
            ["id", "org_id"],
            ["id"],
            versionColumn: null,
            tenantColumn: "org_id",
            tenantProviderType: typeof(Guid)
        );

        var join = new JoinTable(
            TableName.From("course_tags"),
            courses,
            tags,
            KeyColumns.Of("course_id"),
            KeyColumns.Of("tag_id")
        );

        await Assert.That(join.JoinTenantColumn).IsEqualTo("tenant_id");

        await Assert
            .That(Positional.Render(join.SelectByOwner()))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"t\".\"org_id\" "
                    + "FROM \"tags\" AS \"t\" "
                    + "INNER JOIN \"course_tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"course_id\" = $1 AND \"j\".\"tenant_id\" = $2 AND \"t\".\"org_id\" = $2"
            );

        await Assert
            .That(Positional.Render(join.SelectByOwnersIn()))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"t\".\"org_id\", \"j\".\"course_id\" AS \"__torpor_owner_0\" "
                    + "FROM \"tags\" AS \"t\" "
                    + "INNER JOIN \"course_tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"course_id\" = ANY($1) AND \"j\".\"tenant_id\" = $2 AND \"t\".\"org_id\" = $2"
            );

        await Assert
            .That(Positional.Render(join.DeleteByOwner()))
            .IsEqualTo(
                "DELETE FROM \"course_tags\" WHERE \"course_id\" = $1 AND \"tenant_id\" = $2"
            );

        await Assert
            .That(Positional.Render(join.DeletePair()))
            .IsEqualTo(
                "DELETE FROM \"course_tags\" WHERE \"course_id\" = $1 AND \"tag_id\" = $2 AND \"tenant_id\" = $3"
            );

        await Assert
            .That(Positional.Render(join.Insert()))
            .IsEqualTo(
                "INSERT INTO \"course_tags\" (\"course_id\", \"tag_id\", \"tenant_id\") VALUES ($1, $2, $3)"
            );
    }

    [Test]
    public async Task TenantToGlobalPredicatesOnlyJoinTableTenantColumn()
    {
        var courses = EntityShape.Create(
            TableName.From("courses"),
            ["id", "tenant_id"],
            ["id"],
            versionColumn: null,
            tenantColumn: "tenant_id",
            tenantProviderType: typeof(Guid)
        );
        var tags = EntityShape.Create(TableName.From("tags"), ["id", "name"], ["id"]);

        var join = new JoinTable(
            TableName.From("course_tags"),
            courses,
            tags,
            KeyColumns.Of("course_id"),
            KeyColumns.Of("tag_id"),
            joinTenantColumn: "owner_tenant_id"
        );

        await Assert.That(join.JoinTenantColumn).IsEqualTo("owner_tenant_id");

        await Assert
            .That(Positional.Render(join.SelectByOwner()))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"t\".\"name\" "
                    + "FROM \"tags\" AS \"t\" "
                    + "INNER JOIN \"course_tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"course_id\" = $1 AND \"j\".\"owner_tenant_id\" = $2"
            );

        await Assert
            .That(Positional.Render(join.SelectByOwnersIn()))
            .IsEqualTo(
                "SELECT \"t\".\"id\", \"t\".\"name\", \"j\".\"course_id\" AS \"__torpor_owner_0\" "
                    + "FROM \"tags\" AS \"t\" "
                    + "INNER JOIN \"course_tags\" AS \"j\" ON \"j\".\"tag_id\" = \"t\".\"id\" "
                    + "WHERE \"j\".\"course_id\" = ANY($1) AND \"j\".\"owner_tenant_id\" = $2"
            );
    }

    [Test]
    public async Task RejectsInvalidJoinMetadata()
    {
        var single = EntityShape.Create(TableName.From("courses"), ["id"], ["id"]);
        var target = EntityShape.Create(TableName.From("tags"), ["id"], ["id"]);
        var composite = EntityShape.Create(
            TableName.From("items"),
            ["tenant_id", "id"],
            ["tenant_id", "id"]
        );
        var tenantOwner = EntityShape.Create(
            TableName.From("courses"),
            ["id", "tenant_id"],
            ["id"],
            versionColumn: null,
            tenantColumn: "tenant_id",
            tenantProviderType: typeof(Guid)
        );
        var tenantTarget = EntityShape.Create(
            TableName.From("tags"),
            ["id", "tenant_id"],
            ["id"],
            versionColumn: null,
            tenantColumn: "tenant_id",
            tenantProviderType: typeof(Guid)
        );

        // Default table / blank column names / wrong arity
        await Assert
            .That(() =>
                new JoinTable(default, single, target, KeyColumns.Of("a"), KeyColumns.Of("b"))
            )
            .Throws<ArgumentException>();
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    single,
                    target,
                    KeyColumns.Of(" "),
                    KeyColumns.Of("b")
                )
            )
            .Throws<ArgumentException>();
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    single,
                    target,
                    KeyColumns.Of("a"),
                    KeyColumns.Of("")
                )
            )
            .Throws<ArgumentException>();
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    composite,
                    target,
                    KeyColumns.Of("a"),
                    KeyColumns.Of("b")
                )
            )
            .Throws<ArgumentException>();

        // Duplicate / case-only duplicate within one side
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    composite,
                    target,
                    KeyColumns.Of(["a", "A"]),
                    KeyColumns.Of("b")
                )
            )
            .Throws<ArgumentException>();
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    single,
                    composite,
                    KeyColumns.Of("a"),
                    KeyColumns.Of(["b", "b"])
                )
            )
            .Throws<ArgumentException>();

        // Case-only collision across owner and target
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    composite,
                    composite,
                    KeyColumns.Of(["tenant_id", "course_id"]),
                    KeyColumns.Of(["Tenant_Id", "tag_id"])
                )
            )
            .Throws<ArgumentException>();

        // Non-shared / self-ref reusing every column on either side
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("user_follows"),
                    single,
                    single,
                    KeyColumns.Of("user_id"),
                    KeyColumns.Of("user_id")
                )
            )
            .Throws<ArgumentException>();
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("user_follows"),
                    composite,
                    composite,
                    KeyColumns.Of(["tenant_id", "user_id"]),
                    KeyColumns.Of(["tenant_id", "user_id"])
                )
            )
            .Throws<ArgumentException>();

        // Shared column type mismatch
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    composite,
                    composite,
                    KeyColumns.Of(["tenant_id", "course_id"]),
                    KeyColumns.Of(["tenant_id", "tag_id"]),
                    ownerDefinitions:
                    [
                        new ColumnDefinition("tenant_id", typeof(Guid), isNullable: false),
                        new ColumnDefinition("id", typeof(Guid), isNullable: false),
                    ],
                    targetDefinitions:
                    [
                        new ColumnDefinition("tenant_id", typeof(int), isNullable: false),
                        new ColumnDefinition("id", typeof(Guid), isNullable: false),
                    ]
                )
            )
            .Throws<ArgumentException>();

        // Global -> Tenant forbidden; tenant column on Global -> Global forbidden
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    single,
                    tenantTarget,
                    KeyColumns.Of("course_id"),
                    KeyColumns.Of("tag_id")
                )
            )
            .Throws<ArgumentException>();
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    single,
                    target,
                    KeyColumns.Of("course_id"),
                    KeyColumns.Of("tag_id"),
                    joinTenantColumn: "tenant_id"
                )
            )
            .Throws<ArgumentException>();

        // Tenant column colliding with FK columns (case-insensitive)
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    tenantOwner,
                    tenantTarget,
                    KeyColumns.Of("tenant_id"),
                    KeyColumns.Of("tag_id")
                )
            )
            .Throws<ArgumentException>();
        await Assert
            .That(() =>
                new JoinTable(
                    TableName.From("j"),
                    tenantOwner,
                    tenantTarget,
                    KeyColumns.Of("course_id"),
                    KeyColumns.Of("tag_id"),
                    joinTenantColumn: "TAG_ID"
                )
            )
            .Throws<ArgumentException>();
    }
}
