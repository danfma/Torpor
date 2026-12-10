using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Mapping;

/// <summary>
/// The DDL a catalog derives from its enum columns (ADR-0021, Decision 9): the native types first,
/// then the check constraints, quoted by the dialect.
/// </summary>
public sealed class EnumDdlTests
{
    private static readonly PostgreSqlDialect Dialect = PostgreSqlDialect.Instance;

    [Test]
    public async Task ATextColumnGetsACheckConstraintOverItsLabels()
    {
        var statements = Ddl(
            EnumColumnDefinition.Text(
                "shop",
                "orders",
                "status",
                "orders_status_check",
                "Draft",
                "Placed"
            )
        );

        await Assert.That(statements).HasSingleItem();
        await Assert.That(statements[0].Kind).IsEqualTo(EnumDdlKind.AddCheckConstraint);
        await Assert.That(statements[0].Table).IsEqualTo(TableName.From("shop", "orders"));
        await Assert.That(statements[0].Name).IsEqualTo("orders_status_check");
        await Assert
            .That(statements[0].Sql)
            .IsEqualTo(
                "ALTER TABLE \"shop\".\"orders\" ADD CONSTRAINT \"orders_status_check\" CHECK (\"status\" IN ('Draft', 'Placed'))"
            );
    }

    [Test]
    public async Task AnIntegerColumnGetsACheckConstraintOverItsValues()
    {
        var statements = Ddl(
            EnumColumnDefinition.Numeric(null, "orders", "kind", "orders_kind_check", 0, 1, 2)
        );

        await Assert
            .That(statements[0].Sql)
            .IsEqualTo(
                "ALTER TABLE \"orders\" ADD CONSTRAINT \"orders_kind_check\" CHECK (\"kind\" IN (0, 1, 2))"
            );
    }

    [Test]
    public async Task AFlagsColumnGetsACheckConstraintOverItsMask()
    {
        var statements = Ddl(
            EnumColumnDefinition.Flags(null, "users", "permissions", "users_permissions_check", 7),
            EnumColumnDefinition.Flags(null, "users", "legacy", "users_legacy_check", -8)
        );

        await Assert
            .That(statements.Select(statement => statement.Sql))
            .IsEquivalentTo([
                "ALTER TABLE \"users\" ADD CONSTRAINT \"users_legacy_check\" CHECK ((\"legacy\" & ~(-8)) = 0)",
                "ALTER TABLE \"users\" ADD CONSTRAINT \"users_permissions_check\" CHECK ((\"permissions\" & ~7) = 0)",
            ]);
    }

    [Test]
    public async Task ANativeEnumGetsItsTypeAndNoConstraint()
    {
        var statements = Ddl(
            EnumColumnDefinition.Native(
                "shop",
                "orders",
                "mood",
                "billing.order_status",
                "Draft",
                "Placed"
            )
        );

        await Assert.That(statements).HasSingleItem();
        await Assert.That(statements[0].Kind).IsEqualTo(EnumDdlKind.CreateType);
        await Assert.That(statements[0].Table).IsNull();
        await Assert.That(statements[0].Name).IsEqualTo("billing.order_status");
        await Assert
            .That(statements[0].Sql)
            .IsEqualTo("CREATE TYPE \"billing\".\"order_status\" AS ENUM ('Draft', 'Placed')");
    }

    [Test]
    public async Task AnUnqualifiedNativeTypeIsQuotedOnItsOwn()
    {
        var statements = Ddl(
            EnumColumnDefinition.Native(null, "orders", "mood", "OrderStatus", "Draft")
        );

        await Assert
            .That(statements[0].Sql)
            .IsEqualTo("CREATE TYPE \"OrderStatus\" AS ENUM ('Draft')");
    }

    [Test]
    public async Task TypesComeFirstAndEachStatementOnceInAStableOrder()
    {
        var statements = Ddl(
            EnumColumnDefinition.Text(null, "orders", "status", "orders_status_check", "A"),
            EnumColumnDefinition.Native(null, "orders", "mood", "mood", "Happy", "Sad"),
            EnumColumnDefinition.Native(null, "parcels", "mood", "mood", "Happy", "Sad"),
            EnumColumnDefinition.Numeric("a", "parcels", "kind", "parcels_kind_check", 1),
            EnumColumnDefinition.Text(null, "orders", "status", "orders_status_check", "A")
        );

        await Assert
            .That(statements.Select(statement => $"{statement.Kind}:{statement.Name}"))
            .IsEquivalentTo([
                "CreateType:mood",
                "AddCheckConstraint:parcels_kind_check",
                "AddCheckConstraint:orders_status_check",
            ]);
    }

    [Test]
    public async Task ALabelWithAQuoteIsEscaped()
    {
        var statements = Ddl(EnumColumnDefinition.Text(null, "orders", "status", "c", "it's"));

        await Assert.That(statements[0].Sql).Contains("IN ('it''s')");
    }

    [Test]
    public async Task TwoMappingsThatDeclareOneNativeTypeDifferentlyAreRefused()
    {
        var catalog = new MappingCatalog();

        catalog.AddEnumColumn(EnumColumnDefinition.Native(null, "orders", "mood", "mood", "Happy"));
        catalog.AddEnumColumn(EnumColumnDefinition.Native(null, "parcels", "mood", "mood", "Sad"));

        await Assert
            .That(() => catalog.EnumDdl(Dialect))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("native enum type 'mood'");
    }

    [Test]
    public async Task ADefinitionExposesWhatItWasGiven()
    {
        var definition = EnumColumnDefinition.Text("shop", "orders", "status", "c", "A", "B");

        await Assert.That(definition.Kind).IsEqualTo(EnumColumnKind.Text);
        await Assert.That(definition.Table).IsEqualTo(TableName.From("shop", "orders"));
        await Assert.That(definition.Column).IsEqualTo("status");
        await Assert.That(definition.Labels).IsEquivalentTo(["A", "B"]);
        await Assert.That(definition.Values).IsEmpty();
    }

    [Test]
    public async Task ADefinitionRejectsBlankNamesAndNullLists()
    {
        await Assert
            .That(() => EnumColumnDefinition.Text(null, " ", "status", "c", "A"))
            .Throws<ArgumentException>();
        await Assert
            .That(() => EnumColumnDefinition.Text(null, "orders", "", "c", "A"))
            .Throws<ArgumentException>();
        await Assert
            .That(() => EnumColumnDefinition.Text(null, "orders", "status", null!, "A"))
            .Throws<ArgumentException>();
        await Assert
            .That(() => EnumColumnDefinition.Text(null, "orders", "status", "c", null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ACatalogRejectsANullDefinitionAndANullDialect()
    {
        var catalog = new MappingCatalog();

        await Assert.That(() => catalog.AddEnumColumn(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => catalog.EnumDdl(null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task AFactoryGivesTheDdlOfItsCatalogWithItsOwnDialect()
    {
        await using var source = new NoopDataSource();
        var provider = new DatabaseProvider(Dialect, new NoopBinder(), source)
        {
            WriteBatching = WriteBatching.None,
        };

        var factory = SessionFactory.Create(provider, catalog =>
            catalog.AddEnumColumn(
                EnumColumnDefinition.Text(null, "orders", "status", "orders_status_check", "A")
            )
        );

        await Assert
            .That(factory.EnumDdl().Select(statement => statement.Name))
            .IsEquivalentTo(["orders_status_check"]);
    }

    private static EnumDdlStatement[] Ddl(params EnumColumnDefinition[] columns)
    {
        var catalog = new MappingCatalog();

        foreach (var column in columns)
        {
            catalog.AddEnumColumn(column);
        }

        return [.. catalog.EnumDdl(Dialect)];
    }
}
