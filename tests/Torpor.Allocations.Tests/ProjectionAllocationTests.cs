using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Ordering.Persistence.Orders;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Allocations.Tests;

/// <summary>
/// ADR-0041, Decision 9: a projected row allocates what a hand-written reader of it allocates, and
/// a projected query the pinned bytes, over the scripted driver.
/// </summary>
[NotInParallel]
public sealed class ProjectionAllocationTests
{
    private const int Few = 100;
    private const int Many = 1_000;
    private const int Warmups = 4;
    private const int Repeats = 3;

    private static long _sink;

    [Test]
    public async Task AProjectedRowAllocatesWhatAHandWrittenReaderOfItAllocates()
    {
        var torpor = (double)(Query(Many) - Query(Few)) / (Many - Few);
        var written = (double)(HandWritten(Many) - HandWritten(Few)) / (Many - Few);

        await Assert.That(written).IsGreaterThan(0);
        await Assert.That(torpor - written).IsLessThan(1.0);
    }

    /// <summary>
    /// The session, the criteria, the projection, the command and the list of an empty result, over
    /// what the hand-written reader of the same rows allocates. A real driver's command and reader
    /// come on top. The two frameworks, and what ran before in the process, differ by under 80 bytes.
    /// </summary>
    [Test]
    public async Task AProjectedQueryAllocatesThisMoreThanReadingItsRowsByHand()
    {
        var bytes = Query(0) - HandWritten(0);

        await Assert.That(bytes).IsEqualTo(2_480L).Within(64L);
    }

    /// <summary>
    /// As the query of one value, for a list of one column read into a result. What ran before in
    /// the process moves it: 2,976 to 3,048 bytes were measured, and the pin covers that range.
    /// </summary>
    [Test]
    public async Task AListQueryAllocatesThisMoreThanReadingItsRowsByHand()
    {
        var bytes = ListQuery(0) - HandWrittenResults(0);

        await Assert.That(bytes).IsEqualTo(3_012L).Within(64L);
    }

    [Test]
    public async Task ARowOfAListAllocatesWhatAHandWrittenReaderOfItAllocates()
    {
        var torpor = (double)(ListQuery(Many) - ListQuery(Few)) / (Many - Few);
        var written = (double)(HandWrittenResults(Many) - HandWrittenResults(Few)) / (Many - Few);

        await Assert.That(written).IsGreaterThan(0);
        await Assert.That(torpor - written).IsLessThan(1.0);
    }

    /// <summary>What a generated <c>[Query]</c> with a <c>select</c> calls on every execution.</summary>
    [Test]
    public async Task AColumnProjectedAgainAllocatesNothing()
    {
        var value = Smallest(static () =>
            _sink += Projections.Property(OrderColumns.TotalAmount).OrNull() is null ? 0 : 1
        );

        var reference = Smallest(static () =>
            _sink += Projections.Property(OrderColumns.Number).OrNull() is null ? 0 : 1
        );

        await Assert.That(value).IsEqualTo(0L);
        await Assert.That(reference).IsEqualTo(0L);
    }

    private static DataTable Rows(int count)
    {
        var table = new DataTable();
        table.Columns.Add("total_amount", typeof(decimal));

        for (var i = 0; i < count; i++)
        {
            table.Rows.Add(10.5m);
        }

        return table;
    }

    private static SessionFactory FactoryOver(DataTable table) =>
        SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new NoopBinder(),
                new ScriptedDataSource(
                    new ScriptedDriver { ReaderFor = _ => table.CreateDataReader() }
                )
            ),
            OrderingMappings.AddTo
        );

    /// <summary>A session, a criteria, its list of one column and one list of results.</summary>
    private static long ListQuery(int rows)
    {
        var factory = FactoryOver(Rows(rows));

        return Smallest(() =>
        {
            using var session = factory.OpenStatelessSession();

            _sink += session
                .Query<Order>()
                .SetProjection(
                    Projections
                        .ProjectionList<Order>()
                        .Add(Projections.Property(OrderColumns.TotalAmount))
                )
                .SetResultTransformer(Transformers.AliasToBean<TotalRow>())
                .List()
                .Count;
        });
    }

    /// <summary>The same rows read by hand into the same results.</summary>
    private static long HandWrittenResults(int rows)
    {
        var table = Rows(rows);

        return Smallest(() =>
        {
            using var reader = table.CreateDataReader();
            var results = new List<TotalRow>();

            while (reader.Read())
            {
                results.Add(new TotalRow(reader.GetDecimal(0)));
            }

            _sink += results.Count;
        });
    }

    /// <summary>A session, a criteria, its projection and one synchronous list.</summary>
    private static long Query(int rows)
    {
        var factory = FactoryOver(Rows(rows));

        return Smallest(() =>
        {
            using var session = factory.OpenStatelessSession();

            _sink += session
                .Query<Order>()
                .SetProjection(Projections.Property(OrderColumns.TotalAmount))
                .List()
                .Count;
        });
    }

    /// <summary>The same rows read by hand into a list.</summary>
    private static long HandWritten(int rows)
    {
        var table = Rows(rows);

        return Smallest(() =>
        {
            using var reader = table.CreateDataReader();
            var values = new List<decimal>();

            while (reader.Read())
            {
                values.Add(reader.GetDecimal(0));
            }

            _sink += values.Count;
        });
    }

    private static long Smallest(Action step)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            FlushMeter.BytesAllocatedBy(step);
        }

        var smallest = FlushMeter.BytesAllocatedBy(step);

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            smallest = Math.Min(smallest, FlushMeter.BytesAllocatedBy(step));
        }

        return smallest;
    }
}

internal sealed record TotalRow(decimal TotalAmount);
