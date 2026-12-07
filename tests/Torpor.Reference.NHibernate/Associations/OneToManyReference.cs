using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Associations;

/// <summary>
/// Observes the one-to-many defaults ADR-0009 states for NHibernate (a bag, field access): which side
/// writes the key, what each cascade style does, orphan delete, lazy initialization and the
/// statements a flush and a delete send. Each test uses identifiers of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class OneToManyReference(ReferenceDatabase database)
{
    private async Task SeedBasketWithItemsAsync(
        BasketVariant variant,
        Guid basketId,
        params Guid[] items
    )
    {
        // The factory creates the variant's tables on first use, so ask for it before seeding.
        _ = database.BasketSessions(variant);

        await database.ExecuteAsync(
            $"INSERT INTO {variant.BasketTable} (id) VALUES ($1)",
            basketId
        );

        foreach (var item in items)
        {
            await database.ExecuteAsync(
                $"INSERT INTO {variant.ItemTable} (id, {BasketMapping.KeyColumn}) VALUES ($1, $2)",
                item,
                basketId
            );
        }
    }

    [Test]
    public async Task AddingToAnInverseCollectionAloneInsertsTheChildWithANullKey()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using (var session = database.BasketSessions(variant).OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var basket = Basket.Create(basketId);

            basket.Add(Item.Create(itemId));
            session.Save(basket);
            transaction.Commit();
        }

        // The collection cascaded the insert, but the inverse side writes no key.
        await Assert.That(await database.RowExistsAsync(variant.ItemTable, itemId)).IsTrue();
        await Assert
            .That(
                await database.GuidColumnAsync(variant.ItemTable, BasketMapping.KeyColumn, itemId)
            )
            .IsNull();
    }

    [Test]
    public async Task TheChildsOwnReferenceWritesTheKeyOfAnInverseCollection()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using (var session = database.BasketSessions(variant).OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var basket = Basket.Create(basketId);
            var item = Item.Create(itemId);

            item.PlaceIn(basket);
            basket.Add(item);
            session.Save(basket);
            transaction.Commit();
        }

        await Assert
            .That(
                await database.GuidColumnAsync(variant.ItemTable, BasketMapping.KeyColumn, itemId)
            )
            .IsEqualTo(basketId);
    }

    [Test]
    public async Task AnItemOnlyPointingAtASavedBasketIsNotInsertedByTheBasket()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using (var session = database.BasketSessions(variant).OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var basket = Basket.Create(basketId);

            session.Save(basket);

            // Neither saved nor in the collection: the inverse side never learns about it.
            Item.Create(itemId).PlaceIn(basket);
            transaction.Commit();
        }

        await Assert.That(await database.RowExistsAsync(variant.ItemTable, itemId)).IsFalse();
    }

    [Test]
    public async Task RemovingFromAnInverseCollectionWithoutOrphanDeleteLeavesTheRow()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        await SeedBasketWithItemsAsync(variant, basketId, itemId);

        using (var session = database.BasketSessions(variant).OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var basket = session.Get<Basket>(basketId);

            basket.Remove(basket.Items.Single());
            transaction.Commit();
        }

        await Assert.That(await database.RowExistsAsync(variant.ItemTable, itemId)).IsTrue();
        await Assert
            .That(
                await database.GuidColumnAsync(variant.ItemTable, BasketMapping.KeyColumn, itemId)
            )
            .IsEqualTo(basketId);
    }

    [Test]
    public async Task RemovingFromAnInverseCollectionWithOrphanDeleteDeletesTheRow()
    {
        var variant = BasketVariant.InverseOrphan;
        var basketId = Guid.NewGuid();
        var kept = Guid.NewGuid();
        var removed = Guid.NewGuid();

        await SeedBasketWithItemsAsync(variant, basketId, kept, removed);

        using (var session = database.BasketSessions(variant).OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var basket = session.Get<Basket>(basketId);

            basket.Remove(basket.Items.Single(item => item.Id == removed));
            transaction.Commit();
        }

        await Assert.That(await database.RowExistsAsync(variant.ItemTable, removed)).IsFalse();
        await Assert.That(await database.RowExistsAsync(variant.ItemTable, kept)).IsTrue();
    }

    [Test]
    public async Task DeletingAParentWithOrphanDeleteAlsoDeletesTheItemsRemovedFromItsCollectionBefore()
    {
        var variant = BasketVariant.InverseOrphan;
        var basketId = Guid.NewGuid();
        var kept = Guid.NewGuid();
        var removed = Guid.NewGuid();

        await SeedBasketWithItemsAsync(variant, basketId, kept, removed);

        using (var session = database.BasketSessions(variant).OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var basket = session.Get<Basket>(basketId);

            basket.Remove(basket.Items.Single(item => item.Id == removed));
            session.Delete(basket);
            transaction.Commit();
        }

        await Assert.That(await database.RowExistsAsync(variant.ItemTable, removed)).IsFalse();
        await Assert.That(await database.RowExistsAsync(variant.ItemTable, kept)).IsFalse();
        await Assert.That(await database.RowExistsAsync(variant.BasketTable, basketId)).IsFalse();
    }

    [Test]
    public async Task ReplacingTheCollectionOfALoadedParentWithOrphanDeleteFailsTheFlush()
    {
        var variant = BasketVariant.InverseOrphan;
        var basketId = Guid.NewGuid();

        await SeedBasketWithItemsAsync(variant, basketId, Guid.NewGuid());

        using var session = database.BasketSessions(variant).OpenSession();
        using var transaction = session.BeginTransaction();
        var basket = session.Get<Basket>(basketId);

        basket.ReplaceItems([]);

        await Assert
            .That(() => transaction.Commit())
            .Throws<HibernateException>()
            .WithMessageContaining("no longer referenced");
    }

    [Test]
    public async Task ReplacingTheCollectionOfALoadedParentWithPlainCascadeIsAccepted()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        await SeedBasketWithItemsAsync(variant, basketId, itemId);

        using (var session = database.BasketSessions(variant).OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var basket = session.Get<Basket>(basketId);

            basket.ReplaceItems([]);
            transaction.Commit();
        }

        await Assert.That(await database.RowExistsAsync(variant.ItemTable, itemId)).IsTrue();
    }

    [Test]
    public async Task DeletingAParentCascadesThroughAnUninitializedCollectionByLoadingIt()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var log = new StatementLog();
        var deleteSelects = -1;
        var deletesBeforeFlush = -1;

        await SeedBasketWithItemsAsync(variant, basketId, first, second);

        using (var session = log.Open(database.BasketSessions(variant)))
        {
            using var transaction = session.BeginTransaction();
            var basket = session.Get<Basket>(basketId);

            await Assert.That(NHibernateUtil.IsInitialized(basket.Items)).IsFalse();

            log.Clear();
            session.Delete(basket);

            // The cascade runs inside Delete itself: the collection is loaded and the children are
            // marked before any flush (observed).
            deleteSelects = log.IndexOf("select", variant.ItemTable);
            deletesBeforeFlush = log.IndexOf("delete", "");
            transaction.Commit();
        }

        await Assert.That(await database.RowExistsAsync(variant.ItemTable, first)).IsFalse();
        await Assert.That(await database.RowExistsAsync(variant.ItemTable, second)).IsFalse();
        await Assert.That(await database.RowExistsAsync(variant.BasketTable, basketId)).IsFalse();

        var statements = log.Statements;
        var loadsItems = log.IndexOf("select", variant.ItemTable);
        var deletesItem = log.IndexOf("delete", variant.ItemTable);
        var deletesBasket = log.IndexOf("delete", variant.BasketTable);

        await Assert.That(deleteSelects).IsGreaterThanOrEqualTo(0);
        await Assert.That(deletesBeforeFlush).IsEqualTo(-1);
        await Assert.That(loadsItems).IsGreaterThanOrEqualTo(0);
        await Assert.That(deletesItem).IsGreaterThan(loadsItems);
        await Assert.That(deletesBasket).IsGreaterThan(deletesItem);
    }

    [Test]
    public async Task ALazyCollectionReadAfterTheSessionIsClosedThrowsLazyInitialization()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();

        await SeedBasketWithItemsAsync(variant, basketId, Guid.NewGuid());

        Basket basket;

        using (var session = database.BasketSessions(variant).OpenSession())
        {
            basket = session.Get<Basket>(basketId);
        }

        await Assert.That(NHibernateUtil.IsInitialized(basket.Items)).IsFalse();
        await Assert.That(() => basket.Items.Count).Throws<LazyInitializationException>();
    }

    [Test]
    public async Task AnInitializedCollectionKeepsWorkingAfterTheSessionIsClosed()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();

        await SeedBasketWithItemsAsync(variant, basketId, Guid.NewGuid(), Guid.NewGuid());

        Basket basket;

        using (var session = database.BasketSessions(variant).OpenSession())
        {
            basket = session.Get<Basket>(basketId);

            await Assert.That(basket.Items.Count).IsEqualTo(2);
        }

        await Assert.That(basket.Items.Count).IsEqualTo(2);
    }

    [Test]
    public async Task ALoadedParentHasAnUninitializedCollectionThatLoadsOnceOnFirstRead()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();
        var log = new StatementLog();

        await SeedBasketWithItemsAsync(variant, basketId, Guid.NewGuid());

        using var session = log.Open(database.BasketSessions(variant));
        var basket = session.Get<Basket>(basketId);

        log.Clear();

        await Assert.That(NHibernateUtil.IsInitialized(basket.Items)).IsFalse();
        await Assert.That(log.Statements).IsEmpty();

        _ = basket.Items.Count;
        _ = basket.Items.Count;

        await Assert.That(NHibernateUtil.IsInitialized(basket.Items)).IsTrue();
        await Assert.That(log.Statements.Count).IsEqualTo(1);
        await Assert.That(log.Statements[0]).Contains(variant.ItemTable);
    }

    [Test]
    public async Task TheCollectionOfASavedNewParentIsInitializedAndTheCascadeProbesEachAssignedKeyItself()
    {
        var variant = BasketVariant.InverseAll;
        var log = new StatementLog();

        using var session = log.Open(database.BasketSessions(variant));
        using var transaction = session.BeginTransaction();
        var basket = Basket.Create(Guid.NewGuid());

        basket.Add(Item.Create(Guid.NewGuid()));
        session.Save(basket);

        await Assert.That(NHibernateUtil.IsInitialized(basket.Items)).IsTrue();
        await Assert.That(basket.Items.GetType().Name).Contains("Bag");

        _ = basket.Items.Count;
        transaction.Commit();

        // No load of the collection by foreign key. With an assigned key, though, the cascade first
        // selects each element by its own id to tell a new row from a detached one (observed).
        var selects = log
            .Statements.Where(sql => sql.StartsWith("select", StringComparison.Ordinal))
            .ToList();

        await Assert.That(selects.Count).IsEqualTo(1);
        await Assert.That(selects[0]).Contains("where item_.id=?");
    }

    [Test]
    public async Task AddingToAnUninitializedInverseCollectionDoesNotLoadIt()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var log = new StatementLog();

        await SeedBasketWithItemsAsync(variant, basketId, Guid.NewGuid());

        using (var session = log.Open(database.BasketSessions(variant)))
        {
            using var transaction = session.BeginTransaction();
            var basket = session.Get<Basket>(basketId);
            var item = Item.Create(itemId);

            item.PlaceIn(basket);
            log.Clear();
            basket.Add(item);

            await Assert.That(NHibernateUtil.IsInitialized(basket.Items)).IsFalse();

            transaction.Commit();
        }

        await Assert.That(await database.RowExistsAsync(variant.ItemTable, itemId)).IsTrue();
        await Assert
            .That(
                await database.GuidColumnAsync(variant.ItemTable, BasketMapping.KeyColumn, itemId)
            )
            .IsEqualTo(basketId);
    }

    [Test]
    public async Task ACollectionThatOwnsTheKeyWritesItWithAnUpdateAfterTheInsert()
    {
        var variant = BasketVariant.OwnerAll;
        var basketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var log = new StatementLog();

        using (var session = log.Open(database.BasketSessions(variant)))
        {
            using var transaction = session.BeginTransaction();
            var basket = Basket.Create(basketId);

            basket.Add(Item.Create(itemId));
            session.Save(basket);
            transaction.Commit();
        }

        await Assert
            .That(
                await database.GuidColumnAsync(variant.ItemTable, BasketMapping.KeyColumn, itemId)
            )
            .IsEqualTo(basketId);

        var insert = log.IndexOf("insert into", variant.ItemTable);
        var update = log.IndexOf("update", variant.ItemTable);

        await Assert.That(insert).IsGreaterThanOrEqualTo(0);
        await Assert.That(update).IsGreaterThan(insert);
    }

    [Test]
    public async Task WithCascadeNoneAnItemOnlyInTheCollectionOfAnInverseSideIsNotInserted()
    {
        var variant = BasketVariant.InverseNone;
        var basketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        using (var session = database.BasketSessions(variant).OpenSession())
        {
            using var transaction = session.BeginTransaction();
            var basket = Basket.Create(basketId);

            session.Save(basket);

            var item = Item.Create(itemId);

            item.PlaceIn(basket);
            basket.Add(item);
            transaction.Commit();
        }

        await Assert.That(await database.RowExistsAsync(variant.ItemTable, itemId)).IsFalse();
    }

    [Test]
    public async Task DeletingAChildThatAnInitializedCascadingCollectionStillHoldsFailsTheFlush()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();

        await SeedBasketWithItemsAsync(variant, basketId, itemId);

        using var session = database.BasketSessions(variant).OpenSession();
        using var transaction = session.BeginTransaction();
        var basket = session.Get<Basket>(basketId);

        // Initializes the collection, which still holds the item the session then deletes.
        session.Delete(basket.Items.Single());

        await Assert
            .That(() => transaction.Commit())
            .Throws<ObjectDeletedException>()
            .WithMessageContaining("re-saved by cascade");
    }
}
