using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Ordering.Domain.Orders;
using Torpor.Sessions;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Sql;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// A session whose read steps the explicit report takes apart: it hands out the trackers of the
/// sample's lines and orders and the rows to read, so a step can run alone. It reaches the session's
/// private trackers (<c>[UnsafeAccessor]</c>, no reflection), which is why only the report uses it.
/// Everything a step needs is built before the step is returned, so the step's bytes are its own.
/// </summary>
internal sealed class ReadProbeSession : IDisposable
{
    /// <summary>
    /// The text the probe's column maps are cached under. The probe runs no statement; any text
    /// that no real statement shares will do.
    /// </summary>
    private const string ProbeStatement = "probe";

    private readonly ISession _session;
    private readonly EntityTrackers _trackers;
    private readonly EntityTracker<OrderLine> _lines;
    private readonly EntityColumnMapCache _lineMaps;
    private readonly EntityTracker<Order> _orders;
    private readonly EntityColumnMapCache _orderMaps;
    private readonly int _owners;
    private readonly int _children;

    public ReadProbeSession(ReadWorld world, int owners, int children)
    {
        _owners = owners;
        _children = children;
        _session = world.OpenSession(owners, children);

        var session =
            _session as Session
            ?? throw new ArgumentException("The report needs the session SessionFactory opens.");

        _trackers = Trackers(session);

        _lines = _trackers.For<OrderLine>();
        _lineMaps = _trackers.ColumnMapsOf<OrderLine>();
        _orders = _trackers.For<Order>();
        _orderMaps = _trackers.ColumnMapsOf<Order>();
    }

    /// <summary>Reading every column of every owner and keeping nothing.</summary>
    public Action DriveOwners()
    {
        var reader = new RowSetReader(new OrderRowSet(_owners));

        return () =>
        {
            var total = 0;

            while (reader.Read())
            {
                reader.GetGuid(OrderRowSet.IdColumn);
                total += reader.GetString(OrderRowSet.NumberColumn).Length;
                total += reader.GetString(OrderRowSet.StatusColumn).Length;
                total += reader.GetInt32(OrderRowSet.VersionColumn);
                total += (int)reader.GetDecimal(OrderRowSet.AmountColumn);
                total += reader.GetString(OrderRowSet.CurrencyColumn).Length;
                reader.IsDBNull(OrderRowSet.NotesColumn);
                reader.IsDBNull(OrderRowSet.PlacedAtColumn);
                reader.GetGuid(OrderRowSet.CustomerColumn);
            }

            GC.KeepAlive(total);
        };
    }

    /// <summary>Reading every owner into a staging set and publishing it, as the owners' query does.</summary>
    public Action StageAndPublishOwners()
    {
        var reader = new RowSetReader(new OrderRowSet(_owners));
        var columns = _orderMaps.For(ProbeStatement, reader);

        return () =>
        {
            _orders.OpenStaging();

            while (reader.Read())
            {
                _orders.MaterializeStaged(
                    reader,
                    columns,
                    EntityRefresh.None,
                    ReadMode.NoPromotion,
                    out _
                );
            }

            _orders.PublishStaged();
        };
    }

    /// <summary>Reading every column of every child and keeping nothing: the floor no code gets under.</summary>
    public Action Drive()
    {
        var reader = ReaderOf(Keys(0, _owners));

        return () =>
        {
            var total = 0;

            while (reader.Read())
            {
                reader.GetGuid(OrderLineRowSet.IdColumn);
                total += reader.GetString(OrderLineRowSet.DescriptionColumn).Length;
                total += reader.GetInt32(OrderLineRowSet.QuantityColumn);
                reader.GetGuid(OrderLineRowSet.OrderColumn);
            }

            GC.KeepAlive(total);
        };
    }

    /// <summary>Reading every child into a tracked entity, as a call inside an explicit transaction does.</summary>
    public Action Materialize()
    {
        var reader = ReaderOf(Keys(0, _owners));
        var columns = _lineMaps.For(ProbeStatement, reader);

        return () =>
        {
            while (reader.Read())
            {
                _lines.Materialize(
                    reader,
                    columns,
                    EntityRefresh.None,
                    ReadMode.NoPromotion,
                    out _
                );
            }
        };
    }

    /// <summary>Reading every child into one staging set, without publishing it.</summary>
    public Action StageOnly()
    {
        var reader = ReaderOf(Keys(0, _owners));
        var columns = _lineMaps.For(ProbeStatement, reader);

        return () =>
        {
            _lines.OpenStaging();

            while (reader.Read())
            {
                _lines.MaterializeStaged(
                    reader,
                    columns,
                    EntityRefresh.None,
                    ReadMode.NoPromotion,
                    out _
                );
            }
        };
    }

    /// <summary>Reading the children in calls of <paramref name="batchOwners"/> owners, each published before the next.</summary>
    public Action StageAndPublish(int batchOwners)
    {
        var batches = new List<RowSetReader>();

        for (var first = 0; first < _owners; first += batchOwners)
        {
            batches.Add(ReaderOf(Keys(first, Math.Min(batchOwners, _owners - first))));
        }

        var columns = _lineMaps.For(ProbeStatement, batches[0]);

        return () =>
        {
            foreach (var reader in batches)
            {
                _lines.OpenStaging();

                while (reader.Read())
                {
                    _lines.MaterializeStaged(
                        reader,
                        columns,
                        EntityRefresh.None,
                        ReadMode.NoPromotion,
                        out _
                    );
                }

                _lines.PublishStaged();
            }
        };
    }

    /// <summary>
    /// Reading the children the way a fetch call does: staged, and grouped by the owner each row's
    /// key names, the staging set left open.
    /// </summary>
    public Action Grouped()
    {
        var owners = Keys(0, _owners);
        var reader = ReaderOf(owners);
        var keys = new KeyBatch<Guid>();

        foreach (var owner in owners)
        {
            keys.Add(owner);
            keys.EndKey();
        }

        return () =>
        {
            var grouped = new GroupedEntityList<OrderLine, EntityRows<OrderLine>>(
                new EntityRows<OrderLine>(
                    _lines,
                    _lineMaps,
                    ProbeStatement,
                    ReadMode.NoPromotion
                ).Staged(true),
                keys,
                KeyColumns.Of(OrderLineRowSet.Header[OrderLineRowSet.OrderColumn]),
                new ExecutionProgress()
            );

            _lines.OpenStaging();
            grouped.Begin(reader);

            while (reader.Read())
            {
                grouped.Take(reader);
            }
        };
    }

    /// <summary>
    /// What the session does to each owner's list after the read, as the product's
    /// <c>CollectionChildrenReader</c> does today: look at every child's standing and keep the list
    /// as it is when none was deleted.
    /// </summary>
    public Action WithoutRemoved()
    {
        var groups = GroupsOfLoadedChildren();

        return () =>
        {
            for (var index = 0; index < groups.Length; index++)
            {
                groups[index] = KeptWithoutRemoved(groups[index]);
            }
        };
    }

    /// <summary>Filling one bag per owner from lists already read, as the batch and the fetch do.</summary>
    public Action BagFill()
    {
        var groups = GroupsOfLoadedChildren();
        var loader = new StubCollectionLoader();
        var bags = new PersistentBag<OrderLine>[groups.Length];

        for (var index = 0; index < bags.Length; index++)
        {
            bags[index] = new PersistentBag<OrderLine>(
                new object(),
                loader,
                items: null,
                modified: false
            );
        }

        return () =>
        {
            for (var index = 0; index < bags.Length; index++)
            {
                bags[index].FillLoaded(groups[index]);
            }
        };
    }

    public void Dispose() => _session.Dispose();

    private List<OrderLine>[] GroupsOfLoadedChildren()
    {
        var groups = new List<OrderLine>[_owners];
        var reader = ReaderOf(Keys(0, _owners));
        var columns = _lineMaps.For(ProbeStatement, reader);

        for (var index = 0; index < groups.Length; index++)
        {
            groups[index] = new List<OrderLine>(_children);
        }

        while (reader.Read())
        {
            var slot = Owners.PositionOf(reader.GetGuid(OrderLineRowSet.OrderColumn));

            groups[slot]
                .Add(
                    _lines.Materialize(
                        reader,
                        columns,
                        EntityRefresh.None,
                        ReadMode.NoPromotion,
                        out _
                    )
                );
        }

        return groups;
    }

    /// <summary>
    /// The check <c>CollectionChildrenReader</c> makes of each owner's list: the same scan, and the
    /// list kept when no child was deleted. Where a child was deleted the product copies with a loop
    /// and this copies with <c>FindAll</c>; the probe deletes none, so that branch is never taken.
    /// </summary>
    private List<OrderLine> KeptWithoutRemoved(List<OrderLine> children)
    {
        for (var index = 0; index < children.Count; index++)
        {
            if (_lines.StandingOf(children[index]) == EntityStanding.Removed)
            {
                return children.FindAll(child =>
                    _lines.StandingOf(child) != EntityStanding.Removed
                );
            }
        }

        return children;
    }

    private RowSetReader ReaderOf(Guid[] owners) => new(new OrderLineRowSet(owners, _children));

    private static Guid[] Keys(int first, int count)
    {
        var keys = new Guid[count];

        for (var index = 0; index < count; index++)
        {
            keys[index] = Owners.IdOf(first + index);
        }

        return keys;
    }

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_trackers")]
    private static extern ref EntityTrackers Trackers(Session session);
}
