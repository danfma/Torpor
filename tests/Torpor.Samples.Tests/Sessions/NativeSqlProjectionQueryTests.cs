using System;
using System.Linq;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Ordering.Domain.Pricing;
using Ordering.Persistence.Orders;
using Torpor.Conversion;
using Torpor.Samples.Tests.Projections;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// <c>SetResultTransformer</c> over the fake database, with projections written by hand against
/// the public port (ADR-0006, Decision 7): the typed query's lifecycle, one shared transformer for
/// several factories and sessions, the validation that runs before any I/O, and the column rules
/// that fail before the first row.
/// </summary>
public sealed class NativeSqlProjectionQueryTests
{
    private const string InsertOrder =
        "INSERT INTO \"orders\" (\"id\", \"number\", \"status\", \"notes\", \"placed_at\", \"version\", \"total_amount\", \"total_currency\", \"customer_id\") "
        + "VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)";

    private static readonly Guid First = Guid.Parse("00000000-0000-0000-0000-00000000000a");
    private static readonly Guid Second = Guid.Parse("00000000-0000-0000-0000-00000000000b");

    /// <summary>One transformer for every factory, session and thread of these tests.</summary>
    private static readonly ResultTransformer<OrderDigest> Digests =
        ResultTransformer<OrderDigest>.Generated<OrderDigestProjection>();

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ListReadsEveryRowAndLeavesAnAbsentSettableMemberAsConstructed(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRows(
            Row(First, "kept"),
            [
                [Second, "2026-0002", null],
            ]
        );

        var digests = await session
            .CreateSQLQuery($"SELECT id, number, notes FROM orders")
            .SetResultTransformer(Digests)
            .List(api);

        await Assert.That(digests).Count().IsEqualTo(2);

        await Assert
            .That(digests[0])
            .IsEqualTo(new OrderDigest(OrderId.From(First), "2026-0001", "kept"));

        await Assert.That(digests[1].Notes).IsNull();
        await Assert.That(digests[1].Lines).IsEqualTo(OrderDigest.UnknownLines);
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AColumnOfASettableMemberSetsItWhateverTheColumnOrder(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([
            ("LINES", 4),
            ("Notes", null),
            ("NUMBER", "n"),
            ("Id", First),
        ]);

        var digest = await session
            .CreateSQLQuery($"SELECT 1")
            .SetResultTransformer(Digests)
            .UniqueResult(api);

        await Assert.That(digest!.Lines).IsEqualTo(4);
        await Assert.That(digest.Id).IsEqualTo(OrderId.From(First));
    }

    /// <summary>A row that reads as null still counts as a row: a second one makes the result not unique.</summary>
    [Test]
    public async Task TwoRowsReadAsNullAreNotUnique()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRows(
            [("number", "a")],
            [
                ["b"],
            ]
        );

        await Assert
            .That(() =>
                session
                    .CreateSQLQuery($"SELECT 1")
                    .SetResultTransformer(
                        ResultTransformer<NumberOnly>.Generated<NullReadingProjection>()
                    )
                    .UniqueResult()
            )
            .Throws<NonUniqueResultException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UniqueResultGivesNullForNoRowAndThrowsForTwo(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow(["id", "number", "notes"]);

        var none = await session
            .CreateSQLQuery($"SELECT 1")
            .SetResultTransformer(Digests)
            .UniqueResult(api);

        scenario.Database.ReturnsRows(
            Row(First, null),
            [
                [Second, "2026-0002", null],
            ]
        );

        await Assert.That(none).IsNull();

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT 2")
                    .SetResultTransformer(Digests)
                    .UniqueResult(api)
            )
            .Throws<NonUniqueResultException>()
            .WithMessageContaining("OrderDigest");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SetResultTransformerTakesTheCommandOverAndEachQueryRunsOnce(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT 1");

        await Assert
            .That(() => query.SetResultTransformer<OrderDigest>(null!))
            .Throws<ArgumentNullException>();

        var digests = query.SetResultTransformer(Digests);

        await Assert
            .That(() => query.SetResultTransformer(Digests))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already used");

        await Assert
            .That(() => query.AddEntity<Order>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already used");

        scenario.Database.ReturnsRow(Row(First, null));

        await Assert.That(await digests.List(api)).Count().IsEqualTo(1);

        await Assert
            .That(async () => await digests.UniqueResult(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already used");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    [Test]
    public async Task ACancelledCallLeavesTheQueryUsable()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT 1").SetResultTransformer(Digests);
        using var cancelled = new System.Threading.CancellationTokenSource();

        await cancelled.CancelAsync();

        var list = query.ListAsync(cancelled.Token);
        var unique = query.UniqueResultAsync(cancelled.Token);

        await Assert.That(list.IsCanceled).IsTrue();
        await Assert.That(unique.IsCanceled).IsTrue();
        await Assert.That(scenario.Database.Events).IsEqualTo("");

        scenario.Database.ReturnsRow(Row(First, null));

        await Assert.That(await query.UniqueResultAsync()).IsNotNull();
    }

    /// <summary>
    /// The transformer holds no factory, column map or reader: the same instance serves sessions of
    /// several factories on several threads at once.
    /// </summary>
    [Test]
    public async Task OneTransformerInAStaticFieldServesSeveralFactoriesAndConcurrentSessions()
    {
        await Assert
            .That(ResultTransformer<OrderDigest>.Generated<OrderDigestProjection>())
            .IsSameReferenceAs(Digests);

        var numbers = await Task.WhenAll(
            Enumerable.Range(0, 8).Select(factory => Task.Run(() => NumbersReadBy(factory)))
        );

        await Assert
            .That(string.Join(" | ", numbers))
            .IsEqualTo(
                string.Join(
                    " | ",
                    Enumerable.Range(0, 8).Select(factory => $"{factory}:0,{factory}:1,{factory}:2")
                )
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AComponentMemberThrowsBeforeAnyIOEvenWithPendingWrites(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        session.Add(SessionScenario.NewOrder(First));

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT total_amount AS value FROM orders WHERE 1 = 0")
                    .SetResultTransformer(
                        ResultTransformer<Held<Money>>.Generated<HeldProjection<Money>>()
                    )
                    .List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Member 'Value'")
            .And.WithMessageContaining("Money");

        await Assert.That(scenario.Database.Events).IsEqualTo("");
        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);

        await session.Flush(api);

        await Assert.That(scenario.Database.Persisted.Single().Sql).IsEqualTo(InsertOrder);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullableComponentMemberThrowsBeforeAnyIO(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT NULL AS value")
                    .SetResultTransformer(
                        ResultTransformer<Held<Money?>>.Generated<HeldProjection<Money?>>()
                    )
                    .UniqueResult(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Member 'Value'");

        await Assert.That(scenario.Database.Events).IsEqualTo("");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAmbiguousMemberThrowsBeforeAnyIONullableIncluded(SessionApi api)
    {
        var scenario = new SessionScenario(catalog =>
        {
            SessionScenario.RegisterOrdersAndLabels(catalog);
            catalog.AddStructConversion<OrderId, string, OrderIdAsTextConverter>();
        });

        await using var session = scenario.Factory.OpenSession();

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT id AS value FROM orders")
                    .SetResultTransformer(
                        ResultTransformer<Held<OrderId>>.Generated<HeldProjection<OrderId>>()
                    )
                    .List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");

        await Assert
            .That(async () =>
                await session
                    .CreateSQLQuery($"SELECT id AS value FROM orders")
                    .SetResultTransformer(
                        ResultTransformer<Held<OrderId?>>.Generated<HeldProjection<OrderId?>>()
                    )
                    .List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("ambiguous");

        await Assert.That(scenario.Database.Events).IsEqualTo("");
        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(2);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AMissingNeededColumnThrowsBeforeTheFirstRowEvenForAnEmptyResult(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow(["id", "notes"]);

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1").SetResultTransformer(Digests).List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no column for 'Number'")
            .And.WithMessageContaining("returned: id, notes");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnExtraColumnThrowsBeforeTheFirstRow(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsNoRow(["id", "number", "notes", "status"]);

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1").SetResultTransformer(Digests).List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Column 'status' matches no member");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullInANonNullableMemberThrowsNamingTheMemberAndTheColumn(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("id", First), ("NUMBER", null), ("notes", null)]);

        await Assert
            .That(async () =>
                await session.CreateSQLQuery($"SELECT 1").SetResultTransformer(Digests).List(api)
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Column 'NUMBER' is NULL but member 'Number'");
    }

    /// <summary>
    /// A projection that cannot give its shape fails in <c>SetResultTransformer</c>, which spends
    /// the query and disposes its command, as an unmapped type does in <c>AddEntity</c>.
    /// </summary>
    [Test]
    public async Task AProjectionWhoseShapeThrowsSpendsTheQueryAndDisposesTheCommand()
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();
        var query = session.CreateSQLQuery($"SELECT 1");

        await Assert
            .That(() =>
                query.SetResultTransformer(
                    ResultTransformer<NumberOnly>.Generated<ShapelessProjection>()
                )
            )
            .Throws<NotSupportedException>()
            .WithMessage("No shape.");

        await Assert.That(scenario.Database.StatementsDisposed).IsEqualTo(1);
        await Assert.That(scenario.Database.Events).IsEqualTo("");

        await Assert
            .That(() => query.SetResultTransformer(Digests))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("AddEntity or SetResultTransformer");
    }

    /// <summary>
    /// One hand-written type may project two result types, each with its own shape: their column
    /// maps are cached apart, even for the same statement text.
    /// </summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OneTypeProjectingTwoResultsKeepsTheirColumnMapsApart(SessionApi api)
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("number", "n"), ("notes", "kept")]);

        var number = await session
            .CreateSQLQuery($"SELECT number, notes FROM orders")
            .SetResultTransformer(
                ResultTransformer<NumberOnly>.Generated<NumberOrNotesProjection>()
            )
            .UniqueResult(api);

        scenario.Database.ReturnsRow([("number", "n"), ("notes", "kept")]);

        var notes = await session
            .CreateSQLQuery($"SELECT number, notes FROM orders")
            .SetResultTransformer(ResultTransformer<NotesOnly>.Generated<NumberOrNotesProjection>())
            .UniqueResult(api);

        await Assert.That(number!.Number).IsEqualTo("n");
        await Assert.That(notes!.Notes).IsEqualTo("kept");
    }

    /// <summary>
    /// A call in generic code cannot be replaced at build time (TORP0044, silenced here to reach
    /// the method itself), so it throws, naming the ways out.
    /// </summary>
    [Test]
    public async Task AnAliasToBeanCallNoGeneratorInterceptedThrowsNamingTheWaysOut()
    {
        await Assert
            .That(() => NotIntercepted<OrderDigest>())
            .Throws<NotSupportedException>()
            .WithMessageContaining("OrderDigest")
            .And.WithMessageContaining("ResultTransformer<T>.Generated<TProjection>()")
            .And.WithMessageContaining("generator did not run");
    }

    /// <summary>The same call with a concrete class is replaced by the generated projection.</summary>
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAliasToBeanCallOfAConcreteClassReadsThroughTheGeneratedProjection(
        SessionApi api
    )
    {
        var scenario = new SessionScenario();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([
            ("notes", null),
            ("NUMBER", "n"),
            ("id", First),
            ("lines", 2),
        ]);

        var digest = await session
            .CreateSQLQuery($"SELECT id, number, notes, lines FROM orders")
            .SetResultTransformer(Transformers.AliasToBean<OrderDigest>())
            .UniqueResult(api);

        await Assert
            .That(digest)
            .IsEqualTo(new OrderDigest(OrderId.From(First), "n", null) { Lines = 2 });
    }

#pragma warning disable TORP0044
    private static ResultTransformer<T> NotIntercepted<T>()
        where T : class => Transformers.AliasToBean<T>();
#pragma warning restore TORP0044

    private static string NumbersReadBy(int factory)
    {
        var scenario = new SessionScenario();

        return string.Join(
            ",",
            Enumerable
                .Range(0, 3)
                .Select(call =>
                {
                    using var session = scenario.Factory.OpenSession();

                    scenario.Database.ReturnsRow([
                        ("id", First),
                        ("number", $"{factory}:{call}"),
                        ("notes", null),
                    ]);

                    return session
                        .CreateSQLQuery($"SELECT id, number, notes FROM orders")
                        .SetResultTransformer(Digests)
                        .UniqueResult()!
                        .Number;
                })
        );
    }

    private static (string Name, object? Value)[] Row(Guid id, string? notes) =>
        [("id", id), ("number", "2026-0001"), ("notes", notes)];

    private sealed class OrderIdAsTextConverter : IValueConverter<OrderId, string>
    {
        public static string ToProvider(OrderId value) => value.Value.ToString();

        public static OrderId FromProvider(string value) => OrderId.From(Guid.Parse(value));
    }
}
