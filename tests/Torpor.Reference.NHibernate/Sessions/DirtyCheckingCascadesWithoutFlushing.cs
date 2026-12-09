using System;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Sessions;

/// <summary>ADR-0025's intentional deviation: NHibernate admits cascade children during IsDirty.</summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class DirtyCheckingCascadesWithoutFlushing(ReferenceDatabase database)
{
    [Test]
    public async Task IsDirtyAdmitsANewInverseChildButDoesNotFlushItsInsert()
    {
        var variant = BasketVariant.InverseAll;
        var basketId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var factory = database.BasketSessions(variant);

        await database.ExecuteAsync(
            $"INSERT INTO {variant.BasketTable} (id) VALUES ($1)",
            basketId
        );

        var log = new StatementLog();

        using var session = log.Open(factory);
        using var transaction = session.BeginTransaction();
        var basket = session.Get<Basket>(basketId)!;

        session.FlushMode = FlushMode.Manual;
        NHibernateUtil.Initialize(basket.Items);

        var child = Item.Create(itemId);

        child.PlaceIn(basket);
        basket.Add(child);

        await Assert.That(session.Contains(child)).IsFalse();

        log.Clear();

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert.That(session.Contains(child)).IsTrue();
        await Assert.That(log.IndexOf("insert", variant.ItemTable)).IsEqualTo(-1);
        await Assert.That(await database.RowExistsAsync(variant.ItemTable, itemId)).IsFalse();

        var count = session
            .CreateSQLQuery($"SELECT count(*) FROM {variant.ItemTable} WHERE id = :id")
            .SetParameter("id", itemId)
            .UniqueResult<long>();

        await Assert.That(count).IsEqualTo(0);

        transaction.Rollback();
    }
}
