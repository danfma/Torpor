using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.TenancyFixtures;

namespace Torpor.Tests.Sessions;

/// <summary>
/// The batch loading of a tenant-scoped collection (ADR-0017, Decision 3): the array statement binds
/// the tenant after the keys, and a candidate that fails the ownership check is left out.
/// </summary>
public sealed class TenantBatchLoadingTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Foreign = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    public async Task TheArrayStatementBindsTheTenantAfterTheKeys()
    {
        var database = new BasketRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));

        var tracked = Enumerable
            .Range(1, 4)
            .Select(id => session.Get<TenantBasket, int>(id)!)
            .ToArray();

        session.Initialize(tracked[0].Items);

        await Assert
            .That(database.Texts[^1])
            .Contains("\"basket_id\" = ANY($1) AND \"tenant_id\" = $2");

        await Assert.That(database.Binder.Calls[^2]).IsEqualTo("AddArray<Int32>(1,2,3)");
        await Assert.That(database.Binder.Calls[^1]).IsEqualTo($"Add<Guid>({Tenant})");
        await Assert.That(tracked[0].Items.Single().Id).IsEqualTo(10);
    }

    [Test]
    public async Task ACandidateWhoseTenantWasAlteredInMemoryIsSkippedAndTheTouchedBagStillLoads()
    {
        var database = new BasketRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));

        var tracked = Enumerable
            .Range(1, 4)
            .Select(id => session.Get<TenantBasket, int>(id)!)
            .ToArray();

        tracked[1].Tenant = Foreign;

        session.Initialize(tracked[0].Items);

        await Assert.That(database.Binder.Calls[^2]).IsEqualTo("AddArray<Int32>(1,3,4)");
        await Assert.That(database.Binder.Calls[^1]).IsEqualTo($"Add<Guid>({Tenant})");
        await Assert.That(tracked[0].Items.Single().Id).IsEqualTo(10);
    }

    [Test]
    public async Task ACriteriaFetchBindsTheTenantAfterTheKeysOfTheReturnedParents()
    {
        var database = new BasketRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));

        var baskets = session.Query<TenantBasket>().Fetch(TenantBasketAssociations.Items).List();

        await Assert.That(database.Texts).Count().IsEqualTo(2);

        await Assert
            .That(database.Texts[1])
            .Contains("\"basket_id\" = ANY($1) AND \"tenant_id\" = $2");

        await Assert.That(database.Binder.Calls[^2]).IsEqualTo("AddArray<Int32>(1,2)");
        await Assert.That(database.Binder.Calls[^1]).IsEqualTo($"Add<Guid>({Tenant})");
        await Assert.That(LazyCollections.IsInitialized(baskets[0].Items)).IsTrue();
        await Assert.That(LazyCollections.IsInitialized(baskets[1].Items)).IsTrue();
        await Assert.That(baskets[0].Items.Single().Id).IsEqualTo(10);
        await Assert.That(baskets[1].Items).IsEmpty();
    }

    private sealed class BasketRows
    {
        public BasketRows()
        {
            var driver = new ScriptedDriver { ReaderFor = Read };

            Factory = SessionFactory.Create(
                new DatabaseProvider(
                    PostgreSqlDialect.Instance,
                    Binder,
                    new ScriptedDataSource(driver)
                )
                {
                    WriteBatching = WriteBatching.None,
                },
                catalog =>
                {
                    catalog.Add<TenantBasketPersistence, TenantBasket, int, TenantBasketSnapshot>();
                    catalog.Add<TenantItemPersistence, TenantItem, int, TenantItemSnapshot>();
                    catalog.Add<GlobalLookupPersistence, GlobalLookup, int, GlobalLookupSnapshot>();
                }
            );
        }

        public RecordingBinder Binder { get; } = new();

        public SessionFactory Factory { get; }

        public List<string> Texts { get; } = [];

        private DataTableReader Read(DbCommand command)
        {
            Texts.Add(command.CommandText);

            var table = new DataTable();

            table.Columns.Add("id", typeof(int));
            table.Columns.Add("tenant_id", typeof(Guid));

            if (command.CommandText.Contains("tenant_baskets", StringComparison.Ordinal))
            {
                table.Columns.Add("lookup_id", typeof(int));

                if (command.CommandText.Contains("\"id\" = $1", StringComparison.Ordinal))
                {
                    table.Rows.Add(KeyOfGet(), Tenant, 1);
                }
                else
                {
                    table.Rows.Add(1, Tenant, 1);
                    table.Rows.Add(2, Tenant, 1);
                }
            }
            else
            {
                table.Columns.Add("basket_id", typeof(int));
                table.Rows.Add(10, Tenant, 1);
            }

            return table.CreateDataReader();
        }

        private int KeyOfGet()
        {
            var call = Binder.Calls[^2];

            return int.Parse(
                call[(call.IndexOf('(') + 1)..^1],
                System.Globalization.CultureInfo.InvariantCulture
            );
        }
    }
}
