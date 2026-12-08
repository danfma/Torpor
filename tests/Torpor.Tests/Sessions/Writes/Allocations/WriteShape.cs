using System;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions.Writes.Allocations;

/// <summary>
/// One kind of entity the allocation probe writes, new or modified: how to build N of them, add
/// them to a session and change them. Each shape opens its own session over a scripted driver that
/// batches, so the flush runs the atomic batch or the batch in a transaction a real driver would.
/// </summary>
internal abstract class WriteShape
{
    public abstract string Name { get; }

    /// <summary>
    /// Opens a session holding <paramref name="count"/> entities ready to flush: new ones, or, for an
    /// update, ones the session has already written and accepted and the caller then changed.
    /// </summary>
    /// <param name="count">The number of entities.</param>
    /// <param name="modified">Whether the entities are loaded and changed instead of new.</param>
    /// <returns>The session, and the work the probe measures.</returns>
    public abstract PreparedFlush Prepare(int count, bool modified);

    /// <summary>The orders of the insert and update benchmarks: versioned, own a collection, a money component.</summary>
    public static WriteShape Orders { get; } =
        new WriteShape<Order>(
            "Order (versioned, owns a collection)",
            static count => CreateOrders(count),
            static (order, number) => order.Annotate($"note {number}")
        );

    /// <summary>An entity with no version, no collection and no reference.</summary>
    public static WriteShape Tags { get; } =
        new WriteShape<Tag>(
            "Tag (no version, no collection)",
            static count => CreateTags(count),
            static (tag, number) => tag.Relabel($"label {number}")
        );

    private static Order[] CreateOrders(int count)
    {
        var orders = new Order[count];

        for (var index = 0; index < count; index++)
        {
            orders[index] = new Order(
                OrderId.From(Guid.NewGuid()),
                OrderNumber.From("probe"),
                Money.From(99.9m, CurrencyCode.From("BRL"))
            );
        }

        return orders;
    }

    private static Tag[] CreateTags(int count)
    {
        var tags = new Tag[count];

        for (var index = 0; index < count; index++)
        {
            tags[index] = new Tag(Guid.NewGuid(), "probe");
        }

        return tags;
    }

    internal static SessionFactory FactoryOver(ScriptedDriver driver)
    {
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        );

        return SessionFactory.Create(
            provider with
            {
                WriteBatching = WriteBatching.Atomic,
            },
            static catalog =>
            {
                OrderingMappings.AddTo(catalog);
                catalog.Add<TagPersistence, Tag, Guid, TagSnapshot>();
            }
        );
    }
}

internal sealed class WriteShape<TEntity>(
    string name,
    Func<int, TEntity[]> create,
    Action<TEntity, int> modify
) : WriteShape
    where TEntity : class
{
    // One factory per shape, as an application has one: its statement text and caches are paid once.
    private readonly SessionFactory _factory = FactoryOver(
        new ScriptedDriver { SupportsBatches = true, RecordsEvents = false }
    );

    public override string Name => name;

    public override PreparedFlush Prepare(int count, bool modified)
    {
        var session = (Session)_factory.OpenSession();
        var entities = create(count);

        void AddAll()
        {
            foreach (var entity in entities)
            {
                session.Add(entity);
            }
        }

        if (!modified)
        {
            return new PreparedFlush(session, AddAll, count);
        }

        AddAll();
        session.Flush();

        for (var index = 0; index < entities.Length; index++)
        {
            modify(entities[index], index);
        }

        return new PreparedFlush(session, static () => { }, count);
    }
}
