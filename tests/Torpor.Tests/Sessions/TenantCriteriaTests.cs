using System;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

public sealed class TenantCriteriaTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Foreign = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    [Arguments(false, FlushMode.Auto)]
    [Arguments(true, FlushMode.Auto)]
    [Arguments(false, FlushMode.Commit)]
    [Arguments(true, FlushMode.Commit)]
    [Arguments(false, FlushMode.Manual)]
    [Arguments(true, FlushMode.Manual)]
    public async Task CriteriaFiltersListUniqueAndCount(bool asynchronous, FlushMode mode)
    {
        var binder = new RecordingBinder();
        var driver = new ScriptedDriver { ReaderFor = Read };
        var factory = Factory(driver, binder);

        foreach (var tenant in new[] { Tenant, Foreign })
        {
            using var session = factory.OpenSession(TenantIdentifier.From(tenant));
            session.FlushMode = mode;
            var query = session.Query<TenantWidget>();
            var rows = asynchronous ? await query.ListAsync() : query.List();
            var unique = asynchronous ? await query.UniqueResultAsync() : query.UniqueResult();
            var count = asynchronous ? await query.CountAsync() : query.Count();

            await Assert.That(rows.Count).IsEqualTo(1);
            await Assert.That(rows[0].Tenant).IsEqualTo(tenant);
            await Assert.That(unique).IsSameReferenceAs(rows[0]);
            await Assert.That(count).IsEqualTo(1L);
            await Assert.That(binder.Calls[^1]).IsEqualTo($"Add<Guid>({tenant})");
        }

        DataTableReader Read(DbCommand command)
        {
            var filtered = command.CommandText.Contains(
                "\"tenant_id\" = $1",
                StringComparison.Ordinal
            );
            var tenant = binder.Calls[^1].Contains(Tenant.ToString(), StringComparison.Ordinal)
                ? Tenant
                : Foreign;
            var table = new DataTable();

            if (command.CommandText.StartsWith("SELECT COUNT", StringComparison.Ordinal))
            {
                table.Columns.Add("count", typeof(long));
                table.Rows.Add(filtered ? 1L : 2L);
            }
            else
            {
                table.Columns.Add("id", typeof(int));
                table.Columns.Add("tenant_id", typeof(Guid));
                table.Columns.Add("name", typeof(string));
                table.Rows.Add(1, tenant, "same");

                if (!filtered)
                {
                    table.Rows.Add(1, tenant == Tenant ? Foreign : Tenant, "same");
                }
            }

            return table.CreateDataReader();
        }
    }

    [Test]
    public async Task TenantPredicateSurvivesOrAndPaging()
    {
        var binder = new RecordingBinder();
        var texts = new System.Collections.Generic.List<string>();
        var driver = new ScriptedDriver
        {
            ReaderFor = command =>
            {
                texts.Add(command.CommandText);
                var table = new DataTable();
                table.Columns.Add("count", typeof(long));
                table.Rows.Add(0L);
                return table.CreateDataReader();
            },
        };
        using var session = Factory(driver, binder).OpenSession(TenantIdentifier.From(Tenant));

        var name = Column<TenantWidget, string>.Generated(
            TenantWidgetPersistence.Shape,
            2,
            "C2",
            static (value, sink) => sink.Add(value),
            static (reader, ordinal) => reader.GetString(ordinal)
        );

        var query = session
            .Query<TenantWidget>()
            .Where(Restrictions.Or(name.Eq("a"), name.Eq("b")))
            .OrderBy(name)
            .Skip(3)
            .Take(2);

        query.Count();

        await Assert
            .That(texts[0])
            .Contains("(\"name\" = $1 OR \"name\" = $2) AND \"tenant_id\" = $3");
        await Assert.That(texts[0]).DoesNotContain("LIMIT");
        await Assert
            .That(binder.Calls)
            .IsEquivalentTo(
                ["Add<String>(a)", "Add<String>(b)", $"Add<Guid>({Tenant})"],
                CollectionOrdering.Matching
            );
    }

    private static SessionFactory Factory(ScriptedDriver driver, RecordingBinder binder) =>
        SessionFactory.Create(
            new DatabaseProvider(PostgreSqlDialect.Instance, binder, new ScriptedDataSource(driver))
            {
                WriteBatching = WriteBatching.None,
            },
            catalog =>
                catalog.Add<TenantWidgetPersistence, TenantWidget, int, TenantWidgetSnapshot>()
        );

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task TenantFilterRunsBeforePaging(bool asynchronous)
    {
        var binder = new RecordingBinder();
        var driver = new ScriptedDriver { ReaderFor = Read };
        using var session = Factory(driver, binder).OpenSession(TenantIdentifier.From(Tenant));

        var name = Column<TenantWidget, string>.Generated(
            TenantWidgetPersistence.Shape,
            2,
            "C2",
            static (value, sink) => sink.Add(value),
            static (reader, ordinal) => reader.GetString(ordinal)
        );

        var query = session
            .Query<TenantWidget>()
            .Where(Restrictions.Or(name.Eq("a"), name.Eq("b")))
            .OrderBy(name)
            .Skip(1)
            .Take(1);
        var rows = asynchronous ? await query.ListAsync() : query.List();

        await Assert.That(rows.Count).IsEqualTo(1);
        await Assert.That(rows[0].Name).IsEqualTo("b");
        await Assert
            .That(binder.Calls)
            .IsEquivalentTo(
                [
                    "Add<String>(a)",
                    "Add<String>(b)",
                    $"Add<Guid>({Tenant})",
                    "Add<Int32>(1)",
                    "Add<Int32>(1)",
                ],
                CollectionOrdering.Matching
            );

        static DataTableReader Read(DbCommand command)
        {
            var filtered = command.CommandText.Contains(
                "(\"name\" = $1 OR \"name\" = $2) AND \"tenant_id\" = $3",
                StringComparison.Ordinal
            );
            var paged = command.CommandText.Contains(
                "LIMIT $4 OFFSET $5",
                StringComparison.Ordinal
            );
            var table = new DataTable();
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("tenant_id", typeof(Guid));
            table.Columns.Add("name", typeof(string));
            // Without server filtering, an earlier foreign 'a' occupies the skipped slot.
            table.Rows.Add(paged ? 2 : 1, Tenant, filtered && paged ? "b" : "a");
            return table.CreateDataReader();
        }
    }

    [Test]
    public async Task CountCannotCountAnotherTenant()
    {
        var binder = new RecordingBinder();
        var driver = new ScriptedDriver
        {
            ReaderFor = command =>
            {
                var table = new DataTable();
                table.Columns.Add("count", typeof(long));
                table.Rows.Add(
                    command.CommandText.Contains("\"tenant_id\" = $1", StringComparison.Ordinal)
                        ? 1L
                        : 2L
                );
                return table.CreateDataReader();
            },
        };
        using var session = Factory(driver, binder).OpenSession(TenantIdentifier.From(Tenant));

        await Assert.That(session.Query<TenantWidget>().Count()).IsEqualTo(1L);
    }

    [Test]
    public async Task RenderCacheSeparatesFilterStructureAndPlaceholderStyle()
    {
        var shape = TenantWidgetPersistence.Shape;
        var definition = new CriteriaDefinition<TenantWidget>(new CriteriaSource(shape));

        var unfiltered = definition.Render(
            new(PostgreSqlDialect.Instance, Torpor.Sql.PlaceholderStyle.Positional),
            definition.Select
        );

        var filtered = definition.Render(
            new(
                PostgreSqlDialect.Instance,
                Torpor.Sql.PlaceholderStyle.Positional,
                new CriteriaSource(shape)
            ),
            definition.Select
        );

        var reused = definition.Render(
            new(
                PostgreSqlDialect.Instance,
                Torpor.Sql.PlaceholderStyle.Positional,
                new CriteriaSource(shape)
            ),
            definition.Select
        );

        await Assert.That(unfiltered).DoesNotContain("WHERE");
        await Assert.That(filtered).Contains("\"tenant_id\" = $1");
        await Assert.That(reused).IsSameReferenceAs(filtered);

        await Assert
            .That(
                definition.Render(
                    new(
                        PostgreSqlDialect.Instance,
                        Torpor.Sql.PlaceholderStyle.Named,
                        new CriteriaSource(shape)
                    ),
                    definition.Select
                )
            )
            .Contains("\"tenant_id\" = @p0");

        await Assert
            .That(
                definition.Render(
                    new(PostgreSqlDialect.Instance, Torpor.Sql.PlaceholderStyle.Positional),
                    definition.Select
                )
            )
            .IsEqualTo(unfiltered);
    }
}
