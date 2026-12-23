using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sql.Schema;
using Torpor.Tests.Sessions.SchemaFixtures;
using TUnit.Assertions.Enums;
using static Torpor.Tests.Sessions.SchemaCreation.ScriptedSchema;

namespace Torpor.Tests.Sessions.SchemaCreation.JoinTables;

/// <summary>
/// The join table of an owning many-to-many collection, in the creation script and in schema
/// validation (ADR-0035, Slice 4; ADR-0040, Decision 4).
/// </summary>
public sealed partial class JoinTableSchemaTests
{
    [Test]
    public async Task AJoinTableHasItsKeyBothForeignKeysAndTheSecondIndexInTheOrderOfTheScript()
    {
        var statements = Statements(Articles);

        await Assert
            .That(statements)
            .IsEquivalentTo(
                [
                    "CREATE SCHEMA IF NOT EXISTS \"jt_links\"",
                    Table(
                        "\"jt_articles\"",
                        "jt_articles_pkey",
                        "\"id\"",
                        "\"id\" integer NOT NULL"
                    ),
                    Table("\"jt_labels\"", "jt_labels_pkey", "\"id\"", "\"id\" integer NOT NULL"),
                    Table(
                        "\"jt_links\".\"jt_article_labels\"",
                        "jt_article_labels_pkey",
                        "\"article_id\", \"label_id\"",
                        "\"article_id\" integer NOT NULL",
                        "\"label_id\" integer NOT NULL"
                    ),
                    """ALTER TABLE "jt_links"."jt_article_labels" ADD CONSTRAINT "jt_article_labels_article_id_fkey" FOREIGN KEY ("article_id") REFERENCES "jt_articles" ("id")""",
                    """ALTER TABLE "jt_links"."jt_article_labels" ADD CONSTRAINT "jt_article_labels_label_id_fkey" FOREIGN KEY ("label_id") REFERENCES "jt_labels" ("id")""",
                    """CREATE INDEX "jt_article_labels_label_id_idx" ON "jt_links"."jt_article_labels" ("label_id")""",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task ASharedKeyColumnIsInTheTableAndTheKeyOnce()
    {
        var statements = Of("jt_shelf_books", Shelves);

        await Assert
            .That(statements)
            .IsEquivalentTo(
                [
                    Table(
                        "\"jt_shelf_books\"",
                        "jt_shelf_books_pkey",
                        "\"branch\", \"shelf\", \"isbn\"",
                        "\"branch\" integer NOT NULL",
                        "\"shelf\" integer NOT NULL",
                        "\"isbn\" text NOT NULL"
                    ),
                    """ALTER TABLE "jt_shelf_books" ADD CONSTRAINT "jt_shelf_books_branch_isbn_fkey" FOREIGN KEY ("branch", "isbn") REFERENCES "jt_books" ("branch", "isbn")""",
                    """ALTER TABLE "jt_shelf_books" ADD CONSTRAINT "jt_shelf_books_branch_shelf_fkey" FOREIGN KEY ("branch", "shelf") REFERENCES "jt_shelves" ("branch", "number")""",
                    """CREATE INDEX "jt_shelf_books_branch_isbn_idx" ON "jt_shelf_books" ("branch", "isbn")""",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task ASelfReferenceReferencesItsOwnTableTwice()
    {
        var statements = Of("jt_follows", People);

        await Assert
            .That(statements.Skip(1))
            .IsEquivalentTo(
                [
                    """ALTER TABLE "jt_follows" ADD CONSTRAINT "jt_follows_followed_id_fkey" FOREIGN KEY ("followed_id") REFERENCES "jt_people" ("id")""",
                    """ALTER TABLE "jt_follows" ADD CONSTRAINT "jt_follows_follower_id_fkey" FOREIGN KEY ("follower_id") REFERENCES "jt_people" ("id")""",
                    """CREATE INDEX "jt_follows_followed_id_idx" ON "jt_follows" ("followed_id")""",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task TheTenantColumnOfAJoinTableComesFirstInItsKeysAndTheIndex()
    {
        var statements = Of("jt_organization_roles", Organizations);

        await Assert
            .That(statements)
            .IsEquivalentTo(
                [
                    Table(
                        "\"jt_organization_roles\"",
                        "jt_organization_roles_pkey",
                        "\"link_tenant\", \"organization_id\", \"role_id\"",
                        "\"organization_id\" uuid NOT NULL",
                        "\"role_id\" uuid NOT NULL",
                        "\"link_tenant\" uuid NOT NULL"
                    ),
                    """ALTER TABLE "jt_organization_roles" ADD CONSTRAINT "jt_organization_roles_link_tenant_organization_id_fkey" FOREIGN KEY ("link_tenant", "organization_id") REFERENCES "jt_organizations" ("organization_tenant", "id")""",
                    """ALTER TABLE "jt_organization_roles" ADD CONSTRAINT "jt_organization_roles_link_tenant_role_id_fkey" FOREIGN KEY ("link_tenant", "role_id") REFERENCES "jt_roles" ("role_tenant", "id")""",
                    """CREATE INDEX "jt_organization_roles_link_tenant_role_id_idx" ON "jt_organization_roles" ("link_tenant", "role_id")""",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task AGlobalTargetIsReferencedWithoutTheTenantAndLongNamesAreShortened()
    {
        var table = "jt_regional_distribution_organization_certification_labels";

        var statements = Of(table, Organizations);

        await Assert
            .That(statements[0])
            .IsEqualTo(
                Table(
                    $"\"{table}\"",
                    "jt_regional_distribution_organization_certification_labels_pkey",
                    "\"organization_tenant\", \"regional_organization_id\", \"certification_label_id\"",
                    "\"regional_organization_id\" uuid NOT NULL",
                    "\"certification_label_id\" integer NOT NULL",
                    "\"organization_tenant\" uuid NOT NULL"
                )
            );

        await Assert
            .That(statements[1])
            .EndsWith("FOREIGN KEY (\"certification_label_id\") REFERENCES \"jt_labels\" (\"id\")");

        await Assert
            .That(statements[2])
            .EndsWith(
                "FOREIGN KEY (\"organization_tenant\", \"regional_organization_id\") REFERENCES \"jt_organizations\" (\"organization_tenant\", \"id\")"
            );

        await Assert
            .That(statements[3])
            .EndsWith($"ON \"{table}\" (\"organization_tenant\", \"certification_label_id\")");

        var names = Script(Organizations)
            .Statements.Select(NameOf)
            .OfType<string>()
            .Where(name => name.StartsWith("jt_regional", StringComparison.Ordinal))
            .ToList();

        await Assert.That(names.Count).IsEqualTo(3);

        await Assert
            .That(names.All(name => name.Length <= 63 && Shortened().IsMatch(name)))
            .IsTrue();
    }

    [Test]
    public async Task ValidationExpectsTheColumnsOfAJoinTableAllRequired()
    {
        var catalog = Compile(Organizations);

        var table = catalog
            .ExpectedTables()
            .Single(expected => expected.Table.Name == "jt_organization_roles");

        await Assert
            .That(
                table.Columns.Select(column =>
                    $"{column.Name} {column.Definition!.ProviderType.Name} {column.Definition.IsNullable} {column.ComparesNullability}"
                )
            )
            .IsEquivalentTo(
                [
                    "organization_id Guid False True",
                    "role_id Guid False True",
                    "link_tenant Guid False True",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task ValidationAsksForTheSchemaOfAJoinTable()
    {
        await Assert
            .That(Compile(Articles).NamedSchemas())
            .IsEquivalentTo(["jt_links"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ValidationReportsAMissingJoinTable()
    {
        var mismatches = Mismatches(Database());

        await Assert.That(mismatches).Contains("MissingTable jt_links.jt_article_labels");
    }

    [Test]
    public async Task ValidationReportsAWrongColumnOfAJoinTable()
    {
        var database = Database();

        database
            .Table("jt_links.jt_article_labels")
            .Column("article_id", "int4")
            .Column("label_id", "text", nullable: true);

        var mismatches = Mismatches(database);

        await Assert
            .That(mismatches)
            .Contains("ColumnType jt_links.jt_article_labels.label_id")
            .And.Contains("ColumnAllowsNull jt_links.jt_article_labels.label_id");
    }

    // Either mismatch stops an application that validates at start-up.
    [Test]
    public async Task ValidationReportsAnExtraRequiredColumnOfAJoinTable()
    {
        var database = Database();

        database
            .Table("jt_links.jt_article_labels")
            .Column("article_id", "int4")
            .Column("label_id", "int4")
            .Column("linked_at", "timestamptz");

        var reader = database.Reader();

        var mismatch = Compile(Articles).CompareSchema(database.Build(), reader).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.UnmappedRequiredColumn);
        await Assert.That(mismatch.Column).IsEqualTo("linked_at");
        await Assert.That(mismatch.ToString()).Contains("every INSERT into the table fails");
    }

    [Test]
    public async Task ValidationReportsANullableKeyColumnOfAJoinTable()
    {
        var database = Database();

        database
            .Table("jt_links.jt_article_labels")
            .Column("article_id", "int4")
            .Column("label_id", "int4", nullable: true);

        await Assert
            .That(Mismatches(database))
            .IsEquivalentTo(
                ["ColumnAllowsNull jt_links.jt_article_labels.label_id"],
                CollectionOrdering.Matching
            );
    }

    // Cut to 63 bytes, with the hash of the whole stem before the suffix (ADR-0040, Decision 5).
    [GeneratedRegex("^.{1,50}_[0-9a-f]{8}_(fkey|idx)$")]
    private static partial Regex Shortened();

    private static CatalogBuilder Database()
    {
        var database = CatalogBuilder.Empty();

        database.Table("public.jt_articles").Column("id", "int4");
        database.Table("public.jt_labels").Column("id", "int4");

        return database;
    }

    private static List<string> Mismatches(CatalogBuilder database)
    {
        var reader = database.Reader();

        return
        [
            .. Compile(Articles)
                .CompareSchema(database.Build(), reader)
                .Select(mismatch =>
                    mismatch.Column is { } column
                        ? $"{mismatch.Kind} {mismatch.Table}.{column}"
                        : $"{mismatch.Kind} {mismatch.Table}"
                ),
        ];
    }

    private static string? NameOf(Torpor.Sql.DdlStatement statement) =>
        statement switch
        {
            AddForeignKeyDdl foreignKey => foreignKey.ConstraintName,
            CreateIndexDdl index => index.IndexName,
            _ => null,
        };

    // The statements that create or change one table.
    private static List<string> Of(string table, Action<MappingCatalog> mappings) =>
        [
            .. Statements(mappings)
                .Where(statement =>
                    statement.StartsWith($"CREATE TABLE \"{table}\"", StringComparison.Ordinal)
                    || statement.StartsWith($"ALTER TABLE \"{table}\"", StringComparison.Ordinal)
                    || statement.Contains($" ON \"{table}\" ", StringComparison.Ordinal)
                ),
        ];

    private static string Table(
        string name,
        string key,
        string keyColumns,
        params string[] columns
    ) =>
        $"CREATE TABLE {name} (\n    {string.Join(",\n    ", columns)},\n    CONSTRAINT \"{key}\" PRIMARY KEY ({keyColumns})\n)";

    private static void Articles(MappingCatalog catalog)
    {
        catalog.Add<JtArticlePersistence, JtArticle, int, JtArticleSnapshot>();
        catalog.Add<JtLabelPersistence, JtLabel, int, JtLabelSnapshot>();
    }

    private static void Shelves(MappingCatalog catalog)
    {
        catalog.Add<JtShelfPersistence, JtShelf, JtShelfKey, JtShelfSnapshot>();
        catalog.Add<JtBookPersistence, JtBook, JtBookKey, JtBookSnapshot>();
    }

    private static void People(MappingCatalog catalog) =>
        catalog.Add<JtPersonPersistence, JtPerson, Guid, JtPersonSnapshot>();

    private static void Organizations(MappingCatalog catalog)
    {
        Articles(catalog);
        catalog.Add<JtOrganizationPersistence, JtOrganization, Guid, JtOrganizationSnapshot>();
        catalog.Add<JtRolePersistence, JtRole, Guid, JtRoleSnapshot>();
    }
}
