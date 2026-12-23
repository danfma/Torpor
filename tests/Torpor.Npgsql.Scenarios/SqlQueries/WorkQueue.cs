using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Contexts;

namespace Torpor.Npgsql.Scenarios.SqlQueries;

/// <summary>
/// A context whose <c>[Sql]</c> queries are the statements the first user needs (ADR-0023, slice
/// 2): an insert that is ignored on a conflict of a partial unique index, a claim that skips rows
/// another transaction holds, a bounded delete that returns what it deleted, an advisory lock.
/// </summary>
[Aggregate(typeof(WorkItem))]
internal sealed partial class WorkQueue
{
    internal sealed partial class WorkItemRepository
    {
        /// <summary>Opens an item unless the queue has an open one of that title: the xmin of the new row, or <see langword="null"/>.</summary>
        [Sql(
            "INSERT INTO {WorkItem} ({WorkItem.Id}, {WorkItem.Queue}, {WorkItem.Title}, {WorkItem.State}) VALUES (:id, :queue, :title, 'open') ON CONFLICT ({WorkItem.Queue}, {WorkItem.Title}) WHERE {WorkItem.State} = 'open' DO NOTHING RETURNING xmin"
        )]
        public partial ValueTask<uint?> OpenOnce(
            Guid id,
            string queue,
            string title,
            CancellationToken cancellationToken = default
        );

        /// <summary>Opens an item and ignores any conflict, with no conflict target and no result.</summary>
        [Sql(
            "INSERT INTO {WorkItem} ({WorkItem.Id}, {WorkItem.Queue}, {WorkItem.Title}, {WorkItem.State}) VALUES (:id, :queue, :title, 'open') ON CONFLICT DO NOTHING"
        )]
        public partial ValueTask OpenIfAbsent(Guid id, string queue, string title);

        /// <summary>Claims up to <c>count</c> open items, skipping the rows another transaction holds.</summary>
        [Sql(
            "SELECT {w.*} FROM {WorkItem w} WHERE {w.Queue} = :queue AND {w.State} = 'open' ORDER BY {w.Title} LIMIT :count FOR UPDATE OF w SKIP LOCKED"
        )]
        public partial ValueTask<IList<WorkItem>> Claim(string queue, int count);

        /// <summary>Deletes up to <c>count</c> done items and returns their identifiers.</summary>
        [Sql(
            "DELETE FROM {WorkItem} WHERE {WorkItem.Id} IN (SELECT {WorkItem.Id} FROM {WorkItem} WHERE {WorkItem.Queue} = :queue AND {WorkItem.State} = 'done' ORDER BY {WorkItem.Title} LIMIT :count) RETURNING {WorkItem.Id}"
        )]
        public partial ValueTask<IList<Guid?>> Drain(string queue, int count);

        /// <summary>Counts orders among typed identifiers: an array of a value object is one hole.</summary>
        [Sql("SELECT count(*) FROM orders WHERE id = ANY(:ids)")]
        public partial ValueTask<long> CountOrdersAmong(OrderId[] ids);

        /// <summary>Counts the items of a queue whose row version is one of some: an <c>xid[]</c> hole.</summary>
        [Sql(
            "SELECT count(*) FROM {WorkItem} WHERE {WorkItem.Queue} = :queue AND xmin = ANY(:versions)"
        )]
        public partial ValueTask<long> CountAtVersions(string queue, uint[] versions);

        /// <summary>Counts the items of a queue in a state.</summary>
        [Sql(
            "SELECT count(*) FROM {WorkItem} WHERE {WorkItem.Queue} = :queue AND {WorkItem.State} = :state"
        )]
        public partial ValueTask<long> CountIn(string queue, string state);

        /// <summary>Counts the items among some identifiers: an array is one hole.</summary>
        [Sql("SELECT count(*) FROM {WorkItem} WHERE {WorkItem.Id} = ANY(:ids)")]
        public partial ValueTask<long> CountAmong(Guid[] ids);

        /// <summary>Takes an advisory lock that lasts until the transaction ends, or says another transaction holds it.</summary>
        [Sql("SELECT pg_try_advisory_xact_lock(:key)")]
        public partial ValueTask<bool> TryLock(long key);
    }
}
