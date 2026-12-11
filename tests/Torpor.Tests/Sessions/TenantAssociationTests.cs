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

public sealed class TenantAssociationTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Foreign = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Test]
    public async Task LoadingTheTargetOfAReferenceCannotReadAnotherTenant()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var item = session.Get<TenantItem, int>(3)!;

        // The reference holds a key only; the target of another tenant is not visible to this session.
        await Assert.That(session.Get<TenantBasket, int>(item.Basket.Key)).IsNull();
        await Assert.That(database.Texts[^1]).Contains("\"tenant_id\" = $2");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task InitializingAReferenceCannotLoadATargetOfAnotherTenantAndSaysSo(
        bool asynchronous
    )
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var item = session.Get<TenantItem, int>(3)!;

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                    await session.InitializeAsync(item, TenantItemAssociations.Basket);
                else
                    session.Initialize(item, TenantItemAssociations.Basket);
            })
            .ThrowsExactly<ObjectNotFoundException>()
            .WithMessageContaining("is visible to this session")
            .And.WithMessageContaining(Tenant.ToString());
        await Assert.That(database.Texts[^1]).Contains("\"tenant_id\" = $2");
        await Assert.That(item.Basket.IsLoaded).IsFalse();
    }

    [Test]
    public async Task InitializingAReferenceToAGlobalLookupIsUnfiltered()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = session.Get<TenantBasket, int>(1)!;

        session.Initialize(basket, TenantBasketAssociations.Lookup);

        await Assert.That(basket.Lookup.Target.Name).IsEqualTo("global");
        await Assert.That(database.Texts[^1]).DoesNotContain("tenant_id");
    }

    [Test]
    public async Task ScopedToGlobalLookupIsUnfiltered()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = session.Get<TenantBasket, int>(1)!;
        var lookup = session.Get<GlobalLookup, int>(basket.Lookup.Key)!;

        await Assert.That(lookup.Name).IsEqualTo("global");
        await Assert.That(database.Texts[^1]).DoesNotContain("tenant_id");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task CollectionLoadCannotReadAnotherTenant(bool asynchronous)
    {
        var database = new TenantRows();

        foreach (var tenant in new[] { Tenant, Foreign })
        {
            using var session = database.Factory.OpenSession(TenantIdentifier.From(tenant));
            var basket = session.Get<TenantBasket, int>(1)!;

            if (asynchronous)
            {
                await session.InitializeAsync(basket.Items);
            }
            else
            {
                session.Initialize(basket.Items);
            }

            await Assert.That(basket.Items.Count()).IsEqualTo(1);
            await Assert.That(basket.Items.Single().Tenant).IsEqualTo(tenant);
            await Assert
                .That(database.Texts[^1])
                .Contains("\"basket_id\" = $1 AND \"tenant_id\" = $2");
            await Assert.That(database.Binder.Calls[^1]).IsEqualTo($"Add<Guid>({tenant})");
        }
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task DeleteCascadeCannotLoadOrDeleteAnotherTenant(bool asynchronous, bool unseen)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = unseen ? TenantBasket.Create(1, Tenant) : session.Get<TenantBasket, int>(1)!;

        session.Delete(basket);

        if (asynchronous)
        {
            await session.FlushAsync();
        }
        else
        {
            session.Flush();
        }

        await Assert.That(database.Deletes.Count).IsEqualTo(2);
        await Assert
            .That(
                database.Deletes.All(value =>
                    value.EndsWith(Tenant.ToString(), StringComparison.Ordinal)
                )
            )
            .IsTrue();
        await Assert.That(database.Items.Any(row => row.Tenant == Foreign && row.Id == 1)).IsTrue();
    }

    [Test]
    public async Task OrphanDeletionKeepsOtherTenantChild()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = session.Get<TenantBasket, int>(1)!;

        basket.Remove(basket.Items.Single());
        session.Flush();

        await Assert.That(database.Deletes.Count).IsEqualTo(1);
        await Assert.That(database.Items.Any(row => row.Tenant == Foreign && row.Id == 1)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task LoadedForeignReferenceIsRejectedBeforeAdmission(bool delete)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var item = TenantItem.Create(8, Tenant);
        item.PlaceIn(TenantBasket.Create(1, Foreign));

        await Assert
            .That(() =>
            {
                if (delete)
                    session.Delete(item);
                else
                    session.Add(item);
            })
            .ThrowsExactly<TenantMismatchException>();
        await Assert.That(database.Texts.Count).IsEqualTo(0);
        await Assert.That(database.Deletes.Count).IsEqualTo(0);
    }

    [Test]
    public async Task LoadedForeignReferenceMutationIsRejectedAtCleanFlush()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var item = session.Get<TenantItem, int>(1)!;
        var basket = session.Get<TenantBasket, int>(item.Basket.Key)!;

        // The item holds its basket (same key, so the row stays clean) and the basket then changes owner.
        item.PlaceIn(basket);
        basket.Tenant = Foreign;

        await Assert.That(session.Flush).ThrowsExactly<TenantMismatchException>();
        await Assert.That(database.Deletes.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AlteredOwnerFailsBeforeCollectionRead(bool asynchronous)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = session.Get<TenantBasket, int>(1)!;
        session.Delete(basket);
        basket.Tenant = Foreign;
        var reads = database.Texts.Count;

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                    await session.FlushAsync();
                else
                    session.Flush();
            })
            .ThrowsExactly<TenantMismatchException>();
        await Assert.That(database.Texts.Count).IsEqualTo(reads);
        await Assert.That(database.Deletes.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ForeignQueuedMemberFailsBeforeCollectionLoad(bool asynchronous)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = session.Get<TenantBasket, int>(1)!;
        basket.Add(TenantItem.Create(7, Foreign));
        var reads = database.Texts.Count;

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                    await session.InitializeAsync(basket.Items);
                else
                    session.Initialize(basket.Items);
            })
            .ThrowsExactly<TenantMismatchException>();
        await Assert.That(database.Texts.Count).IsEqualTo(reads);
    }

    [Test]
    public async Task ForeignMemberFailsBeforeCascadeAttachment()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5, Tenant);
        basket.Add(TenantItem.Create(7, Foreign));
        session.Add(basket);

        await Assert.That(session.Flush).ThrowsExactly<TenantMismatchException>();
        await Assert.That(database.Texts.Count).IsEqualTo(0);
        await Assert.That(database.Deletes.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task PersistCascadeFillsTenantOnlyAtChildAdmission(bool asynchronous)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5, Tenant);
        var child = TenantItem.Create(7);
        basket.Add(child);
        session.Add(basket);

        await Assert.That(child.Tenant).IsEqualTo(Guid.Empty);

        if (asynchronous)
        {
            await session.FlushAsync();
        }
        else
        {
            session.Flush();
        }

        await Assert.That(child.Tenant).IsEqualTo(Tenant);
        await Assert.That(session.Get<TenantItem, int>(7)).IsSameReferenceAs(child);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task NewParentWithUnsetTenantIsAdmittedInEitherAddOrder(bool childFirst)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5);
        var item = TenantItem.Create(7);
        item.PlaceIn(basket);

        if (childFirst)
        {
            session.Add(item);
            session.Add(basket);
        }
        else
        {
            session.Add(basket);
            session.Add(item);
        }

        session.Flush();

        await Assert.That(item.Tenant).IsEqualTo(Tenant);
        await Assert.That(basket.Tenant).IsEqualTo(Tenant);
        await Assert.That(database.Deletes.Count).IsEqualTo(2);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ReferenceToNeverAddedParentFailsClosedAtFlush(bool asynchronous)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5);
        var item = TenantItem.Create(7);
        item.PlaceIn(basket);
        session.Add(item);

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await session.FlushAsync();
                }
                else
                {
                    session.Flush();
                }
            })
            .ThrowsExactly<TenantMismatchException>()
            .WithMessageContaining("during flush");

        await Assert.That(basket.Tenant).IsEqualTo(Guid.Empty);
        await Assert.That(database.Texts.Count).IsEqualTo(0);
        await Assert.That(database.Deletes.Count).IsEqualTo(0);
    }

    [Test]
    public async Task RepeatedAddOfATrackedChildWaitsForItsParentAdmission()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5);
        var item = TenantItem.Create(7);
        item.PlaceIn(basket);

        session.Add(item);
        session.Add(item);
        session.Add(basket);
        session.Flush();

        await Assert.That(item.Tenant).IsEqualTo(Tenant);
        await Assert.That(basket.Tenant).IsEqualTo(Tenant);
        await Assert.That(database.Deletes.Count).IsEqualTo(2);
    }

    [Test]
    public async Task RepeatedAddOfATrackedChildStillRefusesAParentOfAnotherTenant()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5);
        var item = TenantItem.Create(7);
        item.PlaceIn(basket);
        session.Add(item);
        basket.Tenant = Foreign;

        await Assert.That(() => session.Add(item)).ThrowsExactly<TenantMismatchException>();
        await Assert.That(database.Texts.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RefusedAdmissionLeavesTheTenantUnset(bool delete)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var owner = TenantBasket.Create(5);
        var intruder = TenantBasket.Create(6);

        session.Add(owner);

        // The owner's list is now its bag in this session: sharing it makes attachment refuse.
        intruder.ReplaceItems((IList<TenantItem>)owner.Items);

        await Assert
            .That(() =>
            {
                if (delete)
                {
                    session.Delete(intruder);
                }
                else
                {
                    session.Add(intruder);
                }
            })
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("must not be shared by two owners");

        await Assert.That(intruder.Tenant).IsEqualTo(Guid.Empty);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UnseenOwnerWithUnsetTenantCascadesInsideTheSessionTenant(bool asynchronous)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(1);

        session.Delete(basket);

        if (asynchronous)
        {
            await session.FlushAsync();
        }
        else
        {
            session.Flush();
        }

        await Assert.That(basket.Tenant).IsEqualTo(Tenant);
        await Assert.That(database.Deletes.Count).IsEqualTo(2);
        await Assert
            .That(
                database.Deletes.All(value =>
                    value.EndsWith(Tenant.ToString(), StringComparison.Ordinal)
                )
            )
            .IsTrue();
        await Assert.That(database.Items.Any(row => row.Tenant == Foreign && row.Id == 1)).IsTrue();
    }

    [Test]
    public async Task DeleteOfChildWithUnsetParentTenantStaysRefused()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var item = TenantItem.Create(7, Tenant);
        item.PlaceIn(TenantBasket.Create(5));

        await Assert.That(() => session.Delete(item)).ThrowsExactly<TenantMismatchException>();
        await Assert.That(database.Texts.Count).IsEqualTo(0);
    }

    [Test]
    public async Task DeleteOfAJustAddedChildWithUnsetParentTenantTakesTheAddBack()
    {
        // Delete only takes back the pending Add (ADR-0013, Decision 6): no row is deleted, so no
        // parent's tenant is needed. A detached Delete (above) would issue a DELETE and stays refused.
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var item = TenantItem.Create(7);
        item.PlaceIn(TenantBasket.Create(5));
        session.Add(item);

        session.Delete(item);
        session.Flush();

        await Assert.That(database.Deletes.Count).IsEqualTo(0);
        await Assert.That(database.Texts.Count).IsEqualTo(0);

        // Untracked: the session has to read the row, and finds none.
        await Assert.That(session.Get<TenantItem, int>(7)).IsNull();
        await Assert.That(database.Texts.Count).IsEqualTo(1);
    }

    [Test]
    public async Task DeleteReturningToADeleteOfAnUnseenRowStillVerifiesTheParentTenant()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5, Tenant);
        var item = TenantItem.Create(7, Tenant);
        item.PlaceIn(basket);

        // Cancelling the delete of an instance the session never saw leaves it new but unseen: its
        // next Delete returns to a DELETE, so it is verified in full.
        session.Delete(item);
        session.Add(item);
        basket.Tenant = Guid.Empty;

        await Assert.That(() => session.Delete(item)).ThrowsExactly<TenantMismatchException>();
        await Assert.That(database.Deletes.Count).IsEqualTo(0);
        await Assert.That(database.Texts.Count).IsEqualTo(0);
    }

    [Test]
    public async Task DeleteOfAJustAddedChildWithParentOfAnotherTenantStaysRefused()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5);
        var item = TenantItem.Create(7);
        item.PlaceIn(basket);
        session.Add(item);
        basket.Tenant = Foreign;

        await Assert.That(() => session.Delete(item)).ThrowsExactly<TenantMismatchException>();
        await Assert.That(database.Deletes.Count).IsEqualTo(0);
        await Assert.That(database.Texts.Count).IsEqualTo(0);
    }

    [Test]
    public async Task ParentAddedAndFlushedAfterTheChildWasTakenBackInsertsNoChild()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5);
        var item = TenantItem.Create(7);
        item.PlaceIn(basket);
        session.Add(item);
        session.Delete(item);

        session.Add(basket);
        session.Flush();

        await Assert.That(basket.Tenant).IsEqualTo(Tenant);
        await Assert.That(database.Deletes.Count).IsEqualTo(1);
        await Assert.That(database.Deletes[0]).Contains("tenant_baskets");
    }

    [Test]
    public async Task ChildInACascadeCollectionTakenBackIsAdmittedAgainByTheParentsPersistCascade()
    {
        // The Delete takes back the Add only. The parent's bag still holds the child, and a Persist
        // cascade admits what it holds (as for a tenantless child; ADR-0009), so the child is
        // inserted with the parent and the tenant is filled at that admission.
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5);
        var item = TenantItem.Create(7);
        basket.Add(item);
        session.Add(item);
        session.Delete(item);

        session.Add(basket);
        session.Flush();

        await Assert.That(item.Tenant).IsEqualTo(Tenant);
        await Assert.That(database.Deletes.Count).IsEqualTo(2);
        await Assert.That(session.Get<TenantItem, int>(7)).IsSameReferenceAs(item);
    }

    [Test]
    public async Task ChildTakenBackCanBeAddedAgainBeforeItsParent()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5);
        var item = TenantItem.Create(7);
        item.PlaceIn(basket);
        session.Add(item);
        session.Delete(item);

        session.Add(item);
        session.Add(basket);
        session.Flush();

        await Assert.That(database.Deletes.Count).IsEqualTo(2);
        await Assert.That(session.Get<TenantItem, int>(7)).IsSameReferenceAs(item);
        await Assert.That(item.Tenant).IsEqualTo(Tenant);
    }

    [Test]
    public async Task TakenBackChildWithAParentOfAnotherTenantIsStillRefusedAtReAdd()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = TenantBasket.Create(5);
        var item = TenantItem.Create(7);
        item.PlaceIn(basket);
        session.Add(item);
        session.Delete(item);
        basket.Tenant = Foreign;

        await Assert.That(() => session.Add(item)).ThrowsExactly<TenantMismatchException>();
        await Assert.That(database.Deletes.Count).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UnsetQueuedMemberNamesAddOrFlushBeforeLoad(bool asynchronous)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = session.Get<TenantBasket, int>(1)!;
        basket.Add(TenantItem.Create(7));
        var reads = database.Texts.Count;

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await session.InitializeAsync(basket.Items);
                }
                else
                {
                    session.Initialize(basket.Items);
                }
            })
            .ThrowsExactly<TenantMismatchException>()
            .WithMessageContaining(
                "during queued collection membership. For a new untracked child with an empty tenant, call session.Add(child), or flush when the collection cascades Persist, before loading the collection"
            );

        await Assert.That(database.Texts.Count).IsEqualTo(reads);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task UnsetQueuedMemberLoadsAfterAddOrFlush(bool flushes)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = session.Get<TenantBasket, int>(1)!;
        var queued = TenantItem.Create(7);
        basket.Add(queued);

        if (flushes)
        {
            session.Flush();
        }
        else
        {
            session.Add(queued);
        }

        session.Initialize(basket.Items);

        await Assert.That(queued.Tenant).IsEqualTo(Tenant);
    }

    [Test]
    public async Task TrackedMemberOfPersistCollectionGetsNoAddAdvice()
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = session.Get<TenantBasket, int>(1)!;
        var member = TenantItem.Create(7);
        basket.Add(member);
        session.Add(member);
        member.Tenant = Foreign;

        var exception = await Assert.That(session.Flush).ThrowsExactly<TenantMismatchException>();

        await Assert.That(exception!.Message).Contains("during persist cascade membership.");
        await Assert.That(exception.Message).DoesNotContain("session.Add");
        await Assert.That(database.Deletes.Count).IsEqualTo(0);
    }

    private sealed class TenantRows
    {
        public TenantRows()
        {
            var driver = new ScriptedDriver
            {
                ReaderFor = command => Override?.Invoke(command) ?? Read(command),
                AffectedFor = Delete,
            };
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
        public List<string> Deletes { get; } = [];
        public Func<DbCommand, DataTableReader>? Override { get; set; }
        public List<(int Id, Guid Tenant, int Basket)> Items { get; } =
        [(1, Tenant, 1), (1, Foreign, 1), (3, Tenant, 9)];

        private DataTableReader Read(DbCommand command)
        {
            Texts.Add(command.CommandText);
            var table = new DataTable();
            var filtered = command.CommandText.Contains(
                "\"tenant_id\" = $2",
                StringComparison.Ordinal
            );
            var tenant = Binder.Calls[^1].Contains(Tenant.ToString(), StringComparison.Ordinal)
                ? Tenant
                : Foreign;
            var keyCall = Binder.Calls[^(filtered ? 2 : 1)];
            var key = int.Parse(
                keyCall[(keyCall.IndexOf('(') + 1)..^1],
                System.Globalization.CultureInfo.InvariantCulture
            );

            table.Columns.Add("id", typeof(int));

            if (command.CommandText.Contains("global_lookups", StringComparison.Ordinal))
            {
                table.Columns.Add("name", typeof(string));
                table.Rows.Add(1, "global");
            }
            else if (command.CommandText.Contains("tenant_baskets", StringComparison.Ordinal))
            {
                table.Columns.Add("tenant_id", typeof(Guid));
                table.Columns.Add("lookup_id", typeof(int));

                if (key == 1 || key == 9 && (!filtered || tenant == Foreign))
                {
                    table.Rows.Add(key, key == 9 ? Foreign : tenant, 1);
                }
            }
            else
            {
                table.Columns.Add("tenant_id", typeof(Guid));
                table.Columns.Add("basket_id", typeof(int));
                var collection = command.CommandText.Contains(
                    "\"basket_id\" = $1",
                    StringComparison.Ordinal
                );

                foreach (
                    var item in Items.Where(row =>
                        (collection ? row.Basket : row.Id) == key
                        && (!filtered || row.Tenant == tenant)
                    )
                )
                {
                    table.Rows.Add(item.Id, item.Tenant, item.Basket);
                }
            }

            return table.CreateDataReader();
        }

        private int Delete(DbCommand command)
        {
            var tenantCall = Binder.Calls[^1];
            Deletes.Add(command.CommandText + " " + tenantCall.TrimEnd(')'));

            if (command.CommandText.Contains("tenant_items", StringComparison.Ordinal))
            {
                var tenant = tenantCall.Contains(Tenant.ToString(), StringComparison.Ordinal)
                    ? Tenant
                    : Foreign;
                Items.RemoveAll(row => row.Id == 1 && row.Tenant == tenant);
            }

            return 1;
        }
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task NativeAssociationRowsRejectForeignDuplicate(
        bool asynchronous,
        bool explicitTransaction
    )
    {
        var database = new TenantRows();
        database.Override = _ =>
        {
            var table = new DataTable();
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("tenant_id", typeof(Guid));
            table.Columns.Add("basket_id", typeof(int));
            table.Rows.Add(1, Tenant, 1);
            table.Rows.Add(1, Foreign, 1);
            return table.CreateDataReader();
        };
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        using var transaction = explicitTransaction ? session.BeginTransaction() : null;
        var query = session
            .CreateSQLQuery($"SELECT id, tenant_id, basket_id FROM tenant_items")
            .AddEntity<TenantItem>();

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                    await query.ListAsync();
                else
                    query.List();
            })
            .ThrowsExactly<TenantMismatchException>()
            .WithMessage(
                "Tenant ownership of 'Torpor.Testing.Publishing.Tenancy.TenantItem' does not match the session during row admission."
            );

        database.Override = null;
        var reads = database.Texts.Count;
        var item = session.Get<TenantItem, int>(1)!;
        await Assert.That(database.Texts.Count).IsEqualTo(reads + (explicitTransaction ? 0 : 1));
        await Assert
            .That(session.Get<TenantBasket, int>(item.Basket.Key)!.Tenant)
            .IsEqualTo(Tenant);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task QueuedSameTenantMemberSurvivesFilteredLoad(bool asynchronous)
    {
        var database = new TenantRows();
        using var session = database.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var basket = session.Get<TenantBasket, int>(1)!;
        var queued = TenantItem.Create(7, Tenant);
        basket.Add(queued);

        if (asynchronous)
            await session.InitializeAsync(basket.Items);
        else
            session.Initialize(basket.Items);

        await Assert.That(basket.Items.Count()).IsEqualTo(2);
        await Assert.That(queued.Tenant).IsEqualTo(Tenant);
        await Assert.That(queued.Basket.Target).IsSameReferenceAs(basket);
    }
}
