using System;
using System.Data;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Collections;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.TenancyFixtures;

namespace Torpor.Tests.Sessions;

public sealed class UntrackedTenantMembershipTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Foreign = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InitializedNonPersistingBagRefusesForeignMemberWithoutCreatingChildTracker(
        bool unset
    )
    {
        var driver = new ScriptedDriver { ReaderFor = _ => OwnerRow() };

        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new RecordingBinder(),
            new ScriptedDataSource(driver)
        )
        {
            WriteBatching = WriteBatching.None,
        };

        var factory = SessionFactory.Create(provider, catalog =>
        {
            catalog.Add<
                NonPersistingBasketPersistence,
                NonPersistingBasket,
                int,
                NonPersistingBasketSnapshot
            >();

            catalog.Add<
                NonPersistingItemPersistence,
                NonPersistingItem,
                int,
                NonPersistingItemSnapshot
            >();
        });

        using var session = factory.OpenSession(TenantIdentifier.From(Tenant));
        var owner = session.Get<NonPersistingBasket, int>(1)!;
        var bag = (PersistentBag<NonPersistingItem>)owner.Items;

        // Initialize an empty bag in memory: no collection SELECT has created a child tracker.
        bag.FillLoaded([]);

        var member = new NonPersistingItem(7, unset ? Guid.Empty : Foreign);

        owner.Add(member);

        var events = driver.Events;

        await Assert.That(bag.IsInitialized).IsTrue();
        await Assert.That(bag.Modified).IsTrue();
        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(member.Tenant).IsEqualTo(unset ? Guid.Empty : Foreign);
        await Assert.That(driver.Events).IsEqualTo(events);
        await Assert.That(session.Flush).ThrowsExactly<TenantMismatchException>();
        await Assert.That(driver.Events).IsEqualTo(events);
    }

    private static DataTableReader OwnerRow()
    {
        var table = new DataTable();

        table.Columns.Add("id", typeof(int));
        table.Columns.Add("tenant_id", typeof(Guid));
        table.Rows.Add(1, Tenant);

        return table.CreateDataReader();
    }
}
