using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Enums;
using Torpor.Sql.Providers;
using Torpor.Sql.Syntax;
using Torpor.Tests.Sql.Providers;
using Torpor.Tests.Sql.Syntax;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sql.Enums;

/// <summary>
/// The DDL a catalog derives from its enum columns (ADR-0021, Decision 9): the core builds syntax
/// nodes, the dialect writes them, the native types come first and then the check constraints.
/// </summary>
public sealed class EnumDdlTests
{
    private static readonly PostgreSqlDialect Dialect = PostgreSqlDialect.Instance;

    [Test]
    public async Task ATextColumnGetsACheckConstraintOverItsLabels()
    {
        var statements = Ddl(
            TextEnumColumn.Of("shop", "orders", "status", "orders_status_check", "Draft", "Placed")
        );

        var constraint = await Assert.That(statements.Single()).IsTypeOf<AddEnumConstraintDdl>();

        await Assert.That(constraint!.Table).IsEqualTo(TableName.From("shop", "orders"));
        await Assert.That(constraint.ConstraintName).IsEqualTo("orders_status_check");
        await Assert
            .That(constraint.Sql)
            .IsEqualTo(
                "ALTER TABLE \"shop\".\"orders\" ADD CONSTRAINT \"orders_status_check\" CHECK (\"status\" IN ('Draft', 'Placed'))"
            );
    }

    [Test]
    public async Task AnIntegerColumnGetsACheckConstraintOverItsValues()
    {
        var statements = Ddl(
            NumericEnumColumn.Of(null, "orders", "kind", "orders_kind_check", 0, 1, 2)
        );

        await Assert
            .That(statements.Single().Sql)
            .IsEqualTo(
                "ALTER TABLE \"orders\" ADD CONSTRAINT \"orders_kind_check\" CHECK (\"kind\" IN (0, 1, 2))"
            );
    }

    [Test]
    public async Task AFlagsColumnGetsACheckConstraintOverItsMask()
    {
        var statements = Ddl(
            FlagsEnumColumn.Of(null, "users", "permissions", "users_permissions_check", 7),
            FlagsEnumColumn.Of(null, "users", "legacy", "users_legacy_check", -8)
        );

        await Assert
            .That(string.Join("\n", statements.Select(statement => statement.Sql)))
            .IsEqualTo(
                "ALTER TABLE \"users\" ADD CONSTRAINT \"users_legacy_check\" CHECK ((\"legacy\" & ~(-8)) = 0)\n"
                    + "ALTER TABLE \"users\" ADD CONSTRAINT \"users_permissions_check\" CHECK ((\"permissions\" & ~7) = 0)"
            );
    }

    [Test]
    public async Task ANativeEnumGetsItsTypeAndNoConstraint()
    {
        var statements = Ddl(
            NativeEnumColumn.Of("shop", "orders", "mood", "billing.order_status", "Draft", "Placed")
        );

        var type = await Assert.That(statements.Single()).IsTypeOf<CreateEnumTypeDdl>();

        await Assert.That(type!.Type).IsEqualTo(DatabaseTypeName.From("billing.order_status"));
        await Assert
            .That(type.Sql)
            .IsEqualTo("CREATE TYPE \"billing\".\"order_status\" AS ENUM ('Draft', 'Placed')");
    }

    [Test]
    public async Task AnUnqualifiedNativeTypeIsQuotedOnItsOwn()
    {
        var statements = Ddl(NativeEnumColumn.Of(null, "orders", "mood", "OrderStatus", "Draft"));

        await Assert
            .That(statements.Single().Sql)
            .IsEqualTo("CREATE TYPE \"OrderStatus\" AS ENUM ('Draft')");
    }

    [Test]
    public async Task TypesComeFirstAndEachStatementOnceInAStableOrder()
    {
        var statements = Ddl(
            TextEnumColumn.Of(null, "orders", "status", "orders_status_check", "A"),
            NativeEnumColumn.Of(null, "orders", "mood", "mood", "Happy", "Sad"),
            NativeEnumColumn.Of(null, "parcels", "mood", "mood", "Happy", "Sad"),
            NumericEnumColumn.Of("a", "parcels", "kind", "parcels_kind_check", 1),
            TextEnumColumn.Of(null, "orders", "status", "orders_status_check", "A")
        );

        await Assert
            .That(
                string.Join(
                    ", ",
                    statements.Select(statement =>
                        statement switch
                        {
                            CreateEnumTypeDdl type => $"type {type.Type}",
                            AddEnumConstraintDdl constraint => $"check {constraint.ConstraintName}",
                            _ => throw new InvalidOperationException(),
                        }
                    )
                )
            )
            .IsEqualTo("type mood, check orders_status_check, check parcels_kind_check");
    }

    [Test]
    public async Task ALabelWithAQuoteIsEscaped()
    {
        var statements = Ddl(TextEnumColumn.Of(null, "orders", "status", "c", "it's"));

        await Assert.That(statements.Single().Sql).Contains("IN ('it''s')");
    }

    [Test]
    public async Task TwoMappingsThatDeclareOneNativeTypeDifferentlyAreRefused()
    {
        var columns = new EnumColumnDefinition[]
        {
            NativeEnumColumn.Of(null, "orders", "mood", "mood", "Happy"),
            NativeEnumColumn.Of(null, "parcels", "mood", "mood", "Sad"),
        };

        await Assert
            .That(() => EnumDdlScript.For(columns, Dialect))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("native enum type 'mood'");
    }

    [Test]
    public async Task NativeTypesAreOrderedBySchemaThenNameAnUnqualifiedOneFirst()
    {
        var statements = Ddl(
            NativeEnumColumn.Of(null, "orders", "mood", "billing.mood", "Happy"),
            NativeEnumColumn.Of(null, "orders", "tone", "tone", "Low")
        );

        await Assert
            .That(statements.Cast<CreateEnumTypeDdl>().Select(type => type.Type.ToString()))
            .IsEquivalentTo(["tone", "billing.mood"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ATypeSpelledTwoWaysIsTwoTypes()
    {
        var statements = Ddl(
            NativeEnumColumn.Of(null, "orders", "mood", "mood", "Happy"),
            NativeEnumColumn.Of(null, "parcels", "mood", "public.mood", "Happy")
        );

        await Assert.That(statements).Count().IsEqualTo(2);
    }

    [Test]
    public async Task EachVariantExposesWhatItWasGiven()
    {
        var text = TextEnumColumn.Of("shop", "orders", "status", "c", "A", "B");
        var numeric = NumericEnumColumn.Of("shop", "orders", "kind", "k", 1, 2);
        var flags = FlagsEnumColumn.Of("shop", "orders", "access", "f", 7);
        var native = NativeEnumColumn.Of("shop", "orders", "mood", "billing.mood", "A");

        await Assert.That(text.Table).IsEqualTo(TableName.From("shop", "orders"));
        await Assert.That(text.Column).IsEqualTo("status");
        await Assert.That(string.Join(",", text.Labels)).IsEqualTo("A,B");
        await Assert.That(string.Join(",", numeric.Values)).IsEqualTo("1,2");
        await Assert.That(flags.Mask).IsEqualTo(7L);
        await Assert.That(native.Type.Schema).IsEqualTo("billing");
        await Assert.That(native.Type.Name).IsEqualTo("mood");
    }

    [Test]
    public async Task ADefinitionRejectsBlankNamesAndEmptyLists()
    {
        await Assert
            .That(() => TextEnumColumn.Of(null, " ", "status", "c", "A"))
            .Throws<ArgumentException>();
        await Assert
            .That(() => TextEnumColumn.Of(null, "orders", "", "c", "A"))
            .Throws<ArgumentException>();
        await Assert
            .That(() => TextEnumColumn.Of(null, "orders", "status", null!, "A"))
            .Throws<ArgumentException>();
        await Assert
            .That(() => TextEnumColumn.Of(null, "orders", "status", "c", null!))
            .Throws<ArgumentNullException>();
        await Assert
            .That(() => TextEnumColumn.Of(null, "orders", "status", "c"))
            .Throws<ArgumentException>();
        await Assert
            .That(() => TextEnumColumn.Of(null, "orders", "status", "c", "A", " "))
            .Throws<ArgumentException>();
        await Assert
            .That(() => NativeEnumColumn.Of(null, "orders", "mood", "mood"))
            .Throws<ArgumentException>();
        await Assert
            .That(() => NativeEnumColumn.Of(null, "orders", "mood", "mood", ""))
            .Throws<ArgumentException>();
        await Assert
            .That(() => NumericEnumColumn.Of(null, "orders", "kind", "c"))
            .Throws<ArgumentException>();
        await Assert
            .That(() => NativeEnumColumn.Of(null, "orders", "mood", "a.b.c", "A"))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task TheScriptRejectsNullColumnsAndANullDialect()
    {
        await Assert.That(() => EnumDdlScript.For(null!, Dialect)).Throws<ArgumentNullException>();
        await Assert.That(() => EnumDdlScript.For([], null!)).Throws<ArgumentNullException>();
        await Assert
            .That(() => new MappingCatalog().AddEnumColumn(null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task ADialectWritesTheNodesItIsGiven()
    {
        var writer = new SqlTextWriter(new QuotingBracketDialect(), PlaceholderStyle.Positional);

        TextEnumCheck.Of("status", ["a"]).Accept(writer);

        await Assert.That(writer.ToString()).IsEqualTo("[status] IN ('a')");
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
                TextEnumColumn.Of(null, "orders", "status", "orders_status_check", "A")
            )
        );

        await Assert.That(factory.EnumDdl().Single()).IsTypeOf<AddEnumConstraintDdl>();
    }

    [Test]
    public async Task ACatalogListsTheColumnsItWasGiven()
    {
        var catalog = new MappingCatalog();

        catalog.AddEnumColumn(TextEnumColumn.Of(null, "orders", "status", "c", "A"));

        await Assert.That(catalog.EnumColumns).Count().IsEqualTo(1);
    }

    private static EnumDdlStatement[] Ddl(params EnumColumnDefinition[] columns) =>
        [.. EnumDdlScript.For(columns, Dialect)];
}
