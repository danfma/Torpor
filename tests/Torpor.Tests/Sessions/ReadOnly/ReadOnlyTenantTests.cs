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
using Torpor.Testing.Sessions;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.TenancyFixtures;
using static Torpor.Tests.Sessions.ReadOnly.ReadOnlyCollectionsTests;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// Read-only entries and tenant ownership (ADR-0032, Decisions 2 and 5, ADR-0017): the flush's
/// ownership scan skips a read-only entry, which is never written, and a promotion verifies the
/// tenant before anything else, so a refusal leaves the entry read-only.
/// </summary>
public sealed class ReadOnlyTenantTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Foreign = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TheOwnershipScanSkipsAReadOnlyEntryAndNotAWritableOne(SessionApi api)
    {
        var database = new BasketRows();
        await using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));

        session.DefaultReadOnly = true;

        var readOnly = await session.Get<TenantBasket, int>(api, 1);

        session.DefaultReadOnly = false;

        var writable = await session.Get<TenantBasket, int>(api, 2);

        readOnly!.Tenant = Foreign;

        await session.Flush(api);

        writable!.Tenant = Foreign;

        await Assert.That(async () => await session.Flush(api)).Throws<TenantMismatchException>();
        await Assert.That(database.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task IsDirtySkipsAReadOnlyEntryInItsOwnershipScanAndNotAWritableOne(SessionApi api)
    {
        var database = new BasketRows();
        await using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));

        session.DefaultReadOnly = true;

        var readOnly = await session.Get<TenantBasket, int>(api, 1);

        session.DefaultReadOnly = false;

        var writable = await session.Get<TenantBasket, int>(api, 2);

        readOnly!.Tenant = Foreign;

        await Assert.That(session.IsDirty()).IsFalse();

        writable!.Tenant = Foreign;

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(database.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReadOnlyEntryMarkedForDeletionIsStillVerified(SessionApi api)
    {
        var database = new BasketRows();
        await using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));

        session.DefaultReadOnly = true;

        var basket = await session.Get<TenantBasket, int>(api, 1);

        session.Delete(basket!);
        basket!.Tenant = Foreign;

        await Assert.That(async () => await session.Flush(api)).Throws<TenantMismatchException>();
        await Assert.That(database.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task APromotingGetVerifiesTheTenantAndARefusalLeavesTheEntryReadOnly(
        SessionApi api
    )
    {
        var database = new BasketRows();
        await using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));

        session.DefaultReadOnly = true;

        var basket = await session.Get<TenantBasket, int>(api, 1);

        basket!.Tenant = Foreign;
        session.DefaultReadOnly = false;

        var refusal = await Assert
            .That(async () => await session.Get<TenantBasket, int>(api, 1))
            .Throws<TenantMismatchException>();

        await Assert.That(refusal!.Message).Contains(TenantOperations.Promote);
        await Assert.That(session.IsReadOnly(basket)).IsTrue();
        await Assert
            .That(() => session.SetReadOnly(basket, false))
            .Throws<TenantMismatchException>();
        await Assert.That(session.IsReadOnly(basket)).IsTrue();

        basket.Tenant = Tenant;
        session.SetReadOnly(basket, false);

        await Assert.That(session.IsReadOnly(basket)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task APromotingRefreshVerifiesTheTenantBeforeItOverwritesTheMembers(SessionApi api)
    {
        var database = new BasketRows();
        await using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));

        session.DefaultReadOnly = true;

        var basket = await session.Get<TenantBasket, int>(api, 1);

        // A refresh first would read the session's tenant back and let the promotion pass.
        basket!.Tenant = Foreign;
        session.DefaultReadOnly = false;

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT * FROM \"tenant_baskets\"")
                    .AddEntity<TenantBasket>(EntityRefresh.Full)
                    .List(api)
            )
            .Throws<TenantMismatchException>();
        await Assert.That(basket.Tenant).IsEqualTo(Foreign);
        await Assert.That(session.IsReadOnly(basket)).IsTrue();
    }

    // The fetch promotes its tracked targets while it resolves the keys, before the call's staging
    // is published and before any reference is written (Fill writes them only after that), so a
    // refused target fails the call with no reference written; a target promoted before the
    // refusal stays writable, as a promotion of a failed call does (ADR-0032, Decision 5).
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReferenceFetchRefusedForAnotherTenantsTargetWritesNoReference(SessionApi api)
    {
        var database = new BasketRows { ItemBaskets = [1, 2] };
        await using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));

        session.DefaultReadOnly = true;

        var first = await session.Get<TenantBasket, int>(api, 1);
        var second = await session.Get<TenantBasket, int>(api, 2);

        second!.Tenant = Foreign;
        session.DefaultReadOnly = false;

        var refusal = await Assert
            .That(async () =>
                await session.Query<TenantItem>().Fetch(TenantItemAssociations.Basket).List(api)
            )
            .Throws<TenantMismatchException>();

        await Assert.That(refusal!.Message).Contains(TenantOperations.Promote);
        await Assert.That(session.IsReadOnly(first!)).IsFalse();
        await Assert.That(session.IsReadOnly(second)).IsTrue();
        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(database.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task AnUnwrittenMemberTheSessionDoesNotTrackIsNotVerifiedForItsTenant(
        SessionApi api,
        BagState bag
    )
    {
        var database = new BasketRows { ItemBaskets = [1] };
        await using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = await ReadOnlyBasket(session, api, bag);

        // Nothing admits this member and no row holds it, so no tenant is owed to it.
        basket.Add(TenantItem.Create(7));
        session.SetReadOnly(basket, false);

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(database.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync, BagState.Unloaded)]
    [Arguments(SessionApi.Async, BagState.Unloaded)]
    [Arguments(SessionApi.Sync, BagState.Loaded)]
    [Arguments(SessionApi.Async, BagState.Loaded)]
    public async Task AnUnwrittenMemberTheSessionTracksIsStillVerifiedForItsTenant(
        SessionApi api,
        BagState bag
    )
    {
        var database = new BasketRows { ItemBaskets = [1] };
        await using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = await ReadOnlyBasket(session, api, bag);
        var tracked = TenantItem.Create(7, Tenant);

        basket.Add(tracked);
        session.Add(tracked);
        session.SetReadOnly(basket, false);
        tracked.Tenant = Foreign;

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(async () => await session.Flush(api)).Throws<TenantMismatchException>();
        await Assert.That(database.Writes).IsEmpty();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMemberWithARowIsStillVerifiedBesideAnUnwrittenOneTheSessionDoesNotTrack(
        SessionApi api
    )
    {
        var database = new BasketRows { ItemBaskets = [1] };
        await using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = await ReadOnlyBasket(session, api, BagState.Loaded);
        var seen = basket.Items.Single();

        basket.Add(TenantItem.Create(7));
        session.SetReadOnly(basket, false);
        seen.Tenant = Foreign;

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(async () => await session.Flush(api)).Throws<TenantMismatchException>();
        await Assert.That(database.Writes).IsEmpty();
    }

    /// <summary>Reads basket 1 read-only, its items read or not as the test asks.</summary>
    private static async ValueTask<TenantBasket> ReadOnlyBasket(
        ISession session,
        SessionApi api,
        BagState bag
    )
    {
        session.DefaultReadOnly = true;

        var basket = (await session.Get<TenantBasket, int>(api, 1))!;

        if (bag == BagState.Loaded)
        {
            await session.Initialize(api, basket.Items);
        }

        return basket;
    }

    private sealed class BasketRows
    {
        public BasketRows()
        {
            var driver = new ScriptedDriver { ReaderFor = Read, AffectedFor = Affect };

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

        public List<string> Writes { get; } = [];

        /// <summary>Gets the basket of each item row a query of items reads, item <c>n</c> at index <c>n - 1</c>.</summary>
        public int[] ItemBaskets { get; init; } = [];

        private int Affect(DbCommand command)
        {
            Writes.Add(command.CommandText);

            return 1;
        }

        private DataTableReader Read(DbCommand command)
        {
            var table = new DataTable();

            table.Columns.Add("id", typeof(int));
            table.Columns.Add("tenant_id", typeof(Guid));

            if (command.CommandText.Contains("tenant_baskets", StringComparison.Ordinal))
            {
                table.Columns.Add("lookup_id", typeof(int));

                if (command.CommandText.Contains("\"id\" = $1", StringComparison.Ordinal))
                {
                    table.Rows.Add(KeyOfGet(), Tenant, DBNull.Value);
                }
                else
                {
                    table.Rows.Add(1, Tenant, DBNull.Value);
                }
            }
            else
            {
                table.Columns.Add("basket_id", typeof(int));

                for (var index = 0; index < ItemBaskets.Length; index++)
                {
                    table.Rows.Add(index + 1, Tenant, ItemBaskets[index]);
                }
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
