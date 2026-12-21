using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Enums;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;
using Torpor.Tests.Diagnostics;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.SchemaFixtures;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

/// <summary>
/// <see cref="SessionFactory.ValidateSchemaAsync(System.Threading.CancellationToken)"/> (ADR-0029)
/// over a hand-built catalog: a matching database passes, each kind of mismatch is reported, and
/// every mismatch of the whole catalog is reported in one exception.
/// </summary>
public sealed class SchemaValidationTests
{
    private static readonly NoopBinder Binder = new();

    [Test]
    public async Task AMatchingDatabasePassesAfterOneReadOverOneConnection()
    {
        var driver = new ScriptedDriver();
        var reader = CatalogBuilder.Matching().Reader();

        await FactoryOver(driver, reader).ValidateSchemaAsync();

        await Assert.That(reader.Reads).IsEqualTo(1);
        await Assert.That(reader.Schemas).IsEqualTo("inventory");
        await Assert.That(driver.ConnectionsCreated).IsEqualTo(1);
        await Assert.That(driver.Events).IsEqualTo("open");
    }

    [Test]
    public async Task BuildingTheFactoryReadsNothing()
    {
        var driver = new ScriptedDriver();
        var reader = CatalogBuilder.Matching().Reader();

        _ = FactoryOver(driver, reader);

        await Assert.That(reader.Reads).IsEqualTo(0);
        await Assert.That(driver.Events).IsEqualTo("");
    }

    [Test]
    public async Task AMissingTableIsReportedOnceNamingTheSearchPathAndNotItsColumns()
    {
        var mismatches = await MismatchesOf(CatalogBuilder.Matching().Drop("public.slots"));

        var mismatch = mismatches.Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.MissingTable);
        await Assert.That(mismatch.Table).IsEqualTo(TableName.From("slots"));
        await Assert.That(mismatch.Column).IsNull();
        await Assert.That(mismatch.Entity).IsEqualTo(typeof(Slot).FullName!);
        await Assert.That(mismatch.Message).Contains("in the search path (public)");
    }

    [Test]
    public async Task AQualifiedTableIsLookedUpInItsSchemaOnly()
    {
        var catalog = CatalogBuilder.Matching();

        catalog.Columns.RemoveAll(column => column.Table.Schema == "inventory");
        catalog.Table("public.appliances").Column("id", "int4");

        var mismatches = await MismatchesOf(catalog);

        await Assert
            .That(Kinds(mismatches))
            .IsEquivalentTo([SchemaMismatchKind.MissingTable], CollectionOrdering.Matching);
        await Assert.That(mismatches[0].Table).IsEqualTo(TableName.From("inventory", "appliances"));
    }

    [Test]
    public async Task AnUnqualifiedTableIsTheOneOfTheFirstSchemaOfTheSearchPathThatHasIt()
    {
        var catalog = CatalogBuilder.Matching();

        // tenant_a.badges comes first in the search path and lacks issued_at; public.badges is complete.
        catalog.SearchPath.Clear();
        catalog.SearchPath.AddRange(["tenant_a", "public"]);
        catalog.Table("tenant_a.badges").Column("id", "int8").Column("tenant_id", "uuid");

        var mismatch = (await MismatchesOf(catalog)).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.MissingColumn);
        await Assert.That(mismatch.Column).IsEqualTo("issued_at");
        await Assert.That(mismatch.Message).Contains("'tenant_a.badges'");
    }

    [Test]
    public async Task AMissingColumnIsReported()
    {
        var mismatch = (
            await MismatchesOf(CatalogBuilder.Matching().Drop("inventory.appliances", "price"))
        ).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.MissingColumn);
        await Assert.That(mismatch.Column).IsEqualTo("price");
        await Assert
            .That(mismatch.Message)
            .IsEqualTo(
                $"Column 'price' of table 'inventory.appliances' (entity '{typeof(Appliance).FullName}') does not exist."
            );
    }

    [Test]
    public async Task AColumnWhoseTypeCannotHoldTheProviderTypeIsReportedNamingBoth()
    {
        var mismatch = (
            await MismatchesOf(
                CatalogBuilder.Matching().Retype("inventory.appliances", "price", "text")
            )
        ).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.ColumnType);
        await Assert.That(mismatch.Column).IsEqualTo("price");
        await Assert.That(mismatch.Message).Contains("is text; the mapping stores System.Decimal");
        await Assert.That(mismatch.Message).Contains("needs numeric");
    }

    [Test]
    [Arguments("level", "int2")]
    [Arguments("level", "int8")]
    [Arguments("version", "int8")]
    [Arguments("crate_id", "text")]
    public async Task IntegerWidthsAndOtherTypesAreExact(string column, string type)
    {
        var mismatch = (
            await MismatchesOf(
                CatalogBuilder.Matching().Retype("inventory.appliances", column, type)
            )
        ).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.ColumnType);
        await Assert.That(mismatch.Column).IsEqualTo(column);
    }

    [Test]
    [Arguments("name", "bpchar")]
    [Arguments("name", "citext")]
    [Arguments("note", "varchar")]
    public async Task TextLengthsAndTextTypesAreTolerated(string column, string type)
    {
        var mismatches = await MismatchesOf(
            CatalogBuilder.Matching().Retype("inventory.appliances", column, type)
        );

        await Assert.That(mismatches).IsEmpty();
    }

    [Test]
    public async Task ANullableColumnForAMemberThatCannotHoldNullIsReported()
    {
        var mismatch = (
            await MismatchesOf(
                CatalogBuilder
                    .Matching()
                    .Change("inventory.appliances", "name", column =>
                        column with
                        {
                            IsNullable = true,
                        }
                    )
            )
        ).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.ColumnAllowsNull);
        await Assert.That(mismatch.Column).IsEqualTo("name");
    }

    [Test]
    public async Task ANotNullColumnForAMemberThatCanHoldNullIsReported()
    {
        var mismatch = (
            await MismatchesOf(
                CatalogBuilder
                    .Matching()
                    .Change("inventory.appliances", "count", column =>
                        column with
                        {
                            IsNullable = false,
                        }
                    )
            )
        ).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.ColumnRejectsNull);
        await Assert.That(mismatch.Column).IsEqualTo("count");
    }

    [Test]
    public async Task NullabilityIsNotComparedWhereTheCatalogCannotSay()
    {
        var catalog = CatalogBuilder
            .Matching()
            .Change("inventory.appliances", "name", column => column with { IsNullable = null })
            .Change("inventory.appliances", "note", column => column with { IsNullable = null });

        await Assert.That(await MismatchesOf(catalog)).IsEmpty();
    }

    [Test]
    public async Task TheEnumConstraintsOfARelationThatIsNoTableAreNotCompared()
    {
        var catalog = CatalogBuilder.Matching();

        // A view enforces no constraint, and says nothing of nullability.
        catalog.Checks.Clear();

        for (var index = 0; index < catalog.Columns.Count; index++)
        {
            if (catalog.Columns[index].Table == TableName.From("inventory", "appliances"))
            {
                catalog.Columns[index] = catalog.Columns[index] with
                {
                    IsTable = false,
                    IsNullable = null,
                };
            }
        }

        await Assert.That(await MismatchesOf(catalog)).IsEmpty();
    }

    [Test]
    public async Task EveryFailureFaultsTheTaskInsteadOfThrowingBeforeIt()
    {
        var routed = RoutedFactory(
            CatalogBuilder.Matching().Reader(),
            CatalogBuilder.Matching().Reader()
        );

        var refused = routed.ValidateSchemaAsync();

        await Assert.That(refused.IsFaulted).IsTrue();
        await Assert.That(refused.Exception!.InnerException).IsTypeOf<InvalidOperationException>();
    }

    [Test]
    public async Task ARequiredColumnNoMappingWritesIsReported()
    {
        var catalog = CatalogBuilder.Matching();

        catalog.Table("public.crates").Column("label", "text");

        var mismatch = (await MismatchesOf(catalog)).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.UnmappedRequiredColumn);
        await Assert.That(mismatch.Table).IsEqualTo(TableName.From("crates"));
        await Assert.That(mismatch.Column).IsEqualTo("label");
    }

    [Test]
    public async Task TheGeneratedVersionIsTheXminSystemColumnOfTypeXid()
    {
        var missing = await MismatchesOf(CatalogBuilder.Matching().Drop("public.stamps", "xmin"));
        var mistyped = await MismatchesOf(
            CatalogBuilder.Matching().Retype("public.stamps", "xmin", "int4")
        );

        await Assert
            .That(Kinds(missing))
            .IsEquivalentTo([SchemaMismatchKind.MissingColumn], CollectionOrdering.Matching);
        await Assert.That(missing[0].Column).IsEqualTo("xmin");
        await Assert
            .That(Kinds(mistyped))
            .IsEquivalentTo([SchemaMismatchKind.ColumnType], CollectionOrdering.Matching);
        await Assert.That(mistyped[0].Message).Contains("needs xid");
    }

    [Test]
    public async Task TheTenantColumnIsAMappedUuid()
    {
        var mismatches = await MismatchesOf(
            CatalogBuilder.Matching().Retype("public.badges", "tenant_id", "text")
        );

        await Assert
            .That(Kinds(mismatches))
            .IsEquivalentTo([SchemaMismatchKind.ColumnType], CollectionOrdering.Matching);
        await Assert.That(mismatches[0].Column).IsEqualTo("tenant_id");
    }

    [Test]
    public async Task TheOwnerKeyOfAKeyOwningCollectionIsComparedByTypeButNotByNullability()
    {
        var missing = await MismatchesOf(
            CatalogBuilder.Matching().Drop("public.slots", "crate_id")
        );
        var mistyped = await MismatchesOf(
            CatalogBuilder.Matching().Retype("public.slots", "crate_id", "int4")
        );
        var nullable = await MismatchesOf(
            CatalogBuilder
                .Matching()
                .Change("public.slots", "crate_id", column => column with { IsNullable = true })
        );

        await Assert
            .That(Kinds(missing))
            .IsEquivalentTo([SchemaMismatchKind.MissingColumn], CollectionOrdering.Matching);
        await Assert.That(missing[0].Table).IsEqualTo(TableName.From("slots"));
        await Assert
            .That(Kinds(mistyped))
            .IsEquivalentTo([SchemaMismatchKind.ColumnType], CollectionOrdering.Matching);
        await Assert.That(mistyped[0].Message).Contains("System.Guid");
        await Assert.That(nullable).IsEmpty();
    }

    [Test]
    public async Task ACompositeOwnerKeyPairsEachColumnWithTheOwnersKeyLeafAtItsPosition()
    {
        static CatalogBuilder Vaults()
        {
            var catalog = CatalogBuilder.Empty();

            catalog.Table("public.vaults").Column("tenant_id", "uuid").Column("id", "int8");
            catalog
                .Table("public.drawers")
                .Column("tenant_id", "uuid")
                .Column("id", "uuid")
                .Column("label", "text")
                .Column("vault_id", "int8");

            return catalog;
        }

        static void Register(MappingCatalog catalog)
        {
            catalog.Add<VaultPersistence, Vault, VaultKey, VaultSnapshot>();
            catalog.Add<DrawerPersistence, Drawer, DrawerKey, DrawerSnapshot>();
        }

        static async Task<string> MismatchesOf(CatalogBuilder catalog)
        {
            try
            {
                await SessionFactory
                    .Create(Provider(new ScriptedDriver(), catalog.Reader()), Register)
                    .ValidateSchemaAsync();

                return "";
            }
            catch (SchemaValidationException exception)
            {
                return string.Join(
                    ",",
                    exception.Mismatches.Select(m => $"{m.Kind}|{m.Table}|{m.Column}")
                );
            }
        }

        await Assert.That(await MismatchesOf(Vaults())).IsEqualTo("");
        await Assert
            .That(await MismatchesOf(Vaults().Drop("public.drawers", "vault_id")))
            .IsEqualTo("MissingColumn|drawers|vault_id");
        await Assert
            .That(await MismatchesOf(Vaults().Retype("public.drawers", "vault_id", "int4")))
            .IsEqualTo("ColumnType|drawers|vault_id");

        // The shared leaf is the child's own key column: compared once, with nullability.
        await Assert
            .That(
                await MismatchesOf(
                    Vaults()
                        .Change("public.drawers", "tenant_id", column =>
                            column with
                            {
                                IsNullable = true,
                            }
                        )
                )
            )
            .IsEqualTo("ColumnAllowsNull|drawers|tenant_id");
    }

    [Test]
    public async Task AMissingNativeEnumTypeIsReported()
    {
        var catalog = CatalogBuilder.Matching();

        catalog.EnumTypes.Clear();

        var mismatch = (await MismatchesOf(catalog)).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.MissingEnumType);
        await Assert.That(mismatch.Column).IsEqualTo("mood");
        await Assert.That(mismatch.Message).Contains("'appliance_mood'");
    }

    [Test]
    public async Task ANativeEnumTypeWithOtherLabelsIsReportedNamingTheDifference()
    {
        var catalog = CatalogBuilder.Matching();

        catalog.EnumTypes[0] = catalog.EnumTypes[0] with { Labels = ["Calm", "Quiet"] };

        var mismatch = (await MismatchesOf(catalog)).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.EnumTypeLabels);
        await Assert.That(mismatch.Message).Contains("missing [Loud]; not declared [Quiet]");
    }

    [Test]
    public async Task ANativeEnumColumnOfAnotherTypeIsReportedNamingTheBoundType()
    {
        var mismatch = (
            await MismatchesOf(
                CatalogBuilder.Matching().Retype("inventory.appliances", "mood", "text")
            )
        ).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.ColumnType);
        await Assert.That(mismatch.Message).Contains("the mapping binds it as appliance_mood");
    }

    [Test]
    public async Task AMissingEnumCheckConstraintIsReported()
    {
        var catalog = CatalogBuilder.Matching();

        catalog.Checks.RemoveAll(check => check.Name == "appliances_status_enum_check");

        var mismatch = (await MismatchesOf(catalog)).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.MissingEnumConstraint);
        await Assert.That(mismatch.Column).IsEqualTo("status");
        await Assert.That(mismatch.Message).Contains("does not exist");
    }

    [Test]
    public async Task AnEnumCheckConstraintOverAnotherColumnIsReported()
    {
        var catalog = CatalogBuilder.Matching();

        catalog.Checks.RemoveAll(check => check.Name == "appliances_level_enum_check");
        catalog.Checks.Add(
            CatalogBuilder.Check("appliances_level_enum_check", "count", [], [1, 2])
        );

        var mismatch = (await MismatchesOf(catalog)).Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.MissingEnumConstraint);
        await Assert.That(mismatch.Message).Contains("does not involve column 'level'");
    }

    [Test]
    public async Task AnEnumCheckConstraintListingOtherValuesIsReported()
    {
        var catalog = CatalogBuilder.Matching();

        catalog.Checks.RemoveAll(check =>
            check.Name.EndsWith("enum_check", StringComparison.Ordinal)
        );
        catalog.Checks.Add(
            CatalogBuilder.Check("appliances_status_enum_check", "status", ["Draft"], [])
        );
        catalog.Checks.Add(
            CatalogBuilder.Check("appliances_level_enum_check", "level", [], [1, 2, 3])
        );
        catalog.Checks.Add(
            CatalogBuilder.Check("appliances_traits_enum_check", "traits", [], [99])
        );

        var mismatches = await MismatchesOf(catalog);

        // The flags constraint is compared by presence only: its mask is not read back.
        await Assert
            .That(Kinds(mismatches))
            .IsEquivalentTo(
                [SchemaMismatchKind.EnumConstraintValues, SchemaMismatchKind.EnumConstraintValues],
                CollectionOrdering.Matching
            );
        await Assert.That(mismatches[0].Column).IsEqualTo("level");
        await Assert.That(mismatches[0].Message).Contains("not declared [3]");
        await Assert.That(mismatches[1].Column).IsEqualTo("status");
        await Assert.That(mismatches[1].Message).Contains("missing [Listed]");
    }

    [Test]
    public async Task EveryMismatchOfTheCatalogIsReportedAtOnceInAStableOrder()
    {
        var catalog = CatalogBuilder
            .Matching()
            .Drop("public.crates")
            .Drop("public.slots", "label")
            .Retype("inventory.appliances", "price", "text")
            .Change("inventory.appliances", "name", column => column with { IsNullable = true })
            .Retype("public.stamps", "xmin", "int4");

        catalog.EnumTypes.Clear();
        catalog.Checks.Clear();

        var exception = await Assert
            .That(() => FactoryOver(new ScriptedDriver(), catalog.Reader()).ValidateSchemaAsync())
            .Throws<SchemaValidationException>();

        string[] expected =
        [
            "crates|",
            "inventory.appliances|level",
            "inventory.appliances|mood",
            "inventory.appliances|name",
            "inventory.appliances|price",
            "inventory.appliances|status",
            "inventory.appliances|traits",
            "slots|label",
            "stamps|xmin",
        ];

        await Assert
            .That(string.Join(",", exception!.Mismatches.Select(m => $"{m.Table}|{m.Column}")))
            .IsEqualTo(string.Join(",", expected));
        await Assert
            .That(exception.Message)
            .StartsWith("The database does not match the Torpor mappings (9 mismatches):");

        foreach (var mismatch in exception.Mismatches)
        {
            await Assert
                .That(exception.Message)
                .Contains(Environment.NewLine + "- " + mismatch.Message);
        }
    }

    [Test]
    public async Task AnEntityWhosePersistenceDescribesNoColumnIsComparedByNamesOnly()
    {
        var catalog = CatalogBuilder.Matching();

        // WidgetPersistence keeps the empty default: a key of any type passes, a missing column does not.
        catalog.Table("public.widgets").Column("id", "int4", nullable: true);

        var factory = SessionFactory.Create(
            Provider(new ScriptedDriver(), catalog.Reader()),
            registrations =>
            {
                Register(registrations);
                registrations.Add<WidgetPersistence, Widget, string, WidgetSnapshot>();
            }
        );

        var exception = await Assert
            .That(() => factory.ValidateSchemaAsync())
            .Throws<SchemaValidationException>();

        await Assert
            .That(exception!.Mismatches.Select(m => $"{m.Kind}|{m.Table}|{m.Column}"))
            .IsEquivalentTo(["MissingColumn|widgets|name"], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ColumnDefinitionsThatDoNotNameTheShapesColumnsAreRefusedAtRegistration()
    {
        var exception = await Assert
            .That(() =>
                new MappingCatalog().Add<
                    MisdescribedWidgetPersistence,
                    Widget,
                    string,
                    WidgetSnapshot
                >()
            )
            .Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("[id, title]");
        await Assert.That(exception.Message).Contains("[id, name]");
    }

    [Test]
    public async Task AProviderWithoutASchemaReaderRefusesBeforeOpeningAConnection()
    {
        var driver = new ScriptedDriver();
        var factory = SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                Binder,
                new ScriptedDataSource(driver)
            ),
            Register
        );

        var exception = await Assert
            .That(() => factory.ValidateSchemaAsync())
            .Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("SchemaReader");
        await Assert.That(driver.Events).IsEqualTo("");
    }

    [Test]
    public async Task UnderDatabaseRoutingTheFactorysOwnDatabaseIsRefused()
    {
        var template = CatalogBuilder.Matching().Reader();
        var factory = RoutedFactory(template, CatalogBuilder.Matching().Reader());

        var exception = await Assert
            .That(() => factory.ValidateSchemaAsync())
            .Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("ValidateSchemaAsync(tenant)");
        await Assert.That(template.Reads).IsEqualTo(0);
    }

    [Test]
    public async Task UnderDatabaseRoutingATenantsRouteIsReadThroughItsOwnReader()
    {
        var template = CatalogBuilder.Matching().Reader();
        var route = CatalogBuilder.Matching().Drop("public.crates").Reader();
        var factory = RoutedFactory(template, route);

        var exception = await Assert
            .That(() => factory.ValidateSchemaAsync(TenantIdentifier.From(Guid.NewGuid())))
            .Throws<SchemaValidationException>();

        await Assert
            .That(Kinds(exception!.Mismatches))
            .IsEquivalentTo([SchemaMismatchKind.MissingTable], CollectionOrdering.Matching);
        await Assert.That(route.Reads).IsEqualTo(1);
        await Assert.That(template.Reads).IsEqualTo(0);
    }

    [Test]
    public async Task ATenantWithoutARouteIsRefusedAsOpeningASessionRefusesIt()
    {
        var factory = SessionFactory.Create(
            Provider(new ScriptedDriver(), CatalogBuilder.Matching().Reader()),
            Register,
            TenantIsolation.Database(new Routes(null))
        );

        await Assert
            .That(() => factory.ValidateSchemaAsync(TenantIdentifier.From(Guid.NewGuid())))
            .Throws<InvalidOperationException>();
        await Assert
            .That(() => factory.ValidateSchemaAsync(default(TenantIdentifier)))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task WithoutDatabaseRoutingTheTenantOverloadIsRefused()
    {
        var factory = FactoryOver(new ScriptedDriver(), CatalogBuilder.Matching().Reader());

        var exception = await Assert
            .That(() => factory.ValidateSchemaAsync(TenantIdentifier.From(Guid.NewGuid())))
            .Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("ValidateSchemaAsync() without a tenant");
    }

    [Test]
    public async Task TheExceptionNeedsAMismatch() =>
        await Assert.That(() => new SchemaValidationException([])).Throws<ArgumentException>();

    private static SchemaMismatchKind[] Kinds(
        System.Collections.Generic.IEnumerable<SchemaMismatch> mismatches
    ) => [.. mismatches.Select(mismatch => mismatch.Kind)];

    private static async Task<System.Collections.Generic.IReadOnlyList<SchemaMismatch>> MismatchesOf(
        CatalogBuilder catalog
    )
    {
        try
        {
            await FactoryOver(new ScriptedDriver(), catalog.Reader()).ValidateSchemaAsync();

            return [];
        }
        catch (SchemaValidationException exception)
        {
            return exception.Mismatches;
        }
    }

    private static SessionFactory FactoryOver(ScriptedDriver driver, ISchemaReader reader) =>
        SessionFactory.Create(Provider(driver, reader), Register);

    private static SessionFactory RoutedFactory(ISchemaReader template, ISchemaReader route) =>
        SessionFactory.Create(
            Provider(new ScriptedDriver(), template),
            Register,
            TenantIsolation.Database(new Routes(Provider(new ScriptedDriver(), route)))
        );

    private static DatabaseProvider Provider(ScriptedDriver driver, ISchemaReader reader) =>
        new(PostgreSqlDialect.Instance, Binder, new ScriptedDataSource(driver))
        {
            WriteBatching = WriteBatching.None,
            SchemaReader = reader,
        };

    /// <summary>The schema fixtures and their enum columns, as the generated <c>AddTo</c> registers them.</summary>
    private static void Register(MappingCatalog catalog)
    {
        catalog.Add<AppliancePersistence, Appliance, int, ApplianceSnapshot>();
        catalog.Add<CratePersistence, Crate, Guid, CrateSnapshot>();
        catalog.Add<SlotPersistence, Slot, Guid, SlotSnapshot>();
        catalog.Add<BadgePersistence, Badge, long, BadgeSnapshot>();
        catalog.Add<StampPersistence, Stamp, int, StampSnapshot>();
        catalog.AddEnumColumn(
            FlagsEnumColumn.Of(
                "inventory",
                "appliances",
                "traits",
                "appliances_traits_enum_check",
                3
            )
        );
        catalog.AddEnumColumn(
            NativeEnumColumn.Of("inventory", "appliances", "mood", "appliance_mood", "Calm", "Loud")
        );
        catalog.AddEnumColumn(
            NumericEnumColumn.Of(
                "inventory",
                "appliances",
                "level",
                "appliances_level_enum_check",
                1,
                2
            )
        );
        catalog.AddEnumColumn(
            TextEnumColumn.Of(
                "inventory",
                "appliances",
                "status",
                "appliances_status_enum_check",
                "Draft",
                "Listed"
            )
        );
    }

    private sealed class Routes(DatabaseProvider? route) : IMultiTenancyConnectionProvider
    {
        public DatabaseProvider ResolveProvider(TenantIdentifier tenant) =>
            route ?? throw new InvalidOperationException("No route is registered.");
    }
}

/// <summary>A widget whose column definitions name another column than its shape's.</summary>
internal sealed class MisdescribedWidgetPersistence
    : WidgetPersistence,
        IEntityPersistence<Widget, string, WidgetSnapshot>
{
    public static System.Collections.Generic.IReadOnlyList<ColumnDefinition> ColumnDefinitions { get; } =
    [new("id", typeof(string), false), new("title", typeof(string), false)];
}
