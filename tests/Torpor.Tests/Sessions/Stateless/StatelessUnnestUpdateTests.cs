using System;
using System.Buffers;
using System.Collections;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Torpor.Diagnostics;
using Torpor.Sessions;
using Torpor.Sessions.Writes;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Sql.Syntax;
using Torpor.Testing.Sessions;
using Torpor.Tests.Diagnostics;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// Single-statement <c>UpdateMultiple</c> via <see cref="ColumnArrayUpdateStatement"/> and its
/// transparent fallback paths (Issue #142).
/// </summary>
public sealed class StatelessUnnestUpdateTests
{
    private const string UpdateCrateUnnest =
        "UPDATE \"crates\" AS \"t\" SET \"title\" = \"v\".\"c0\", \"depot_id\" = \"v\".\"c1\", \"version\" = \"v\".\"c2\" "
        + "FROM unnest($1, $2, $3, $4, $5) WITH ORDINALITY AS \"v\"(\"c0\", \"c1\", \"c2\", \"c3\", \"c4\", \"ord\") "
        + "WHERE \"t\".\"id\" = \"v\".\"c3\" AND \"t\".\"version\" = \"v\".\"c4\" RETURNING \"v\".\"ord\"";

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EmptyUpdateOpensNoConnectionAndSingleRowUsesScalarUpdate(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        var connectionsBefore = world.Driver.ConnectionsCreated;
        await using var session = world.Open();

        await session.UpdateMultiple(api, Array.Empty<Crate>());
        await Assert.That(world.Driver.ConnectionsCreated).IsEqualTo(connectionsBefore);
        await Assert.That(world.Texts).IsEmpty();

        await session.UpdateMultiple(api, StatelessInventory.Crates(1));
        await Assert.That(world.Driver.ReaderCalls).IsEqualTo(0);
        await Assert.That(world.Driver.NonQueryCalls).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(world.Texts).HasSingleItem();
        await Assert.That(world.Texts[0]).DoesNotContain("unnest");
    }

    [Test]
    [MatrixDataSource]
    public async Task MultipleUpdatesSendOneUnnestStatementInATransaction(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        world.ReturnsOrdinals(1, 2, 3);

        await using var scene = await StatelessScene.Open(world, place, api);
        var crates = StatelessInventory.Crates(3);

        await scene.Session.UpdateMultiple(api, crates);

        await Assert
            .That(world.Texts)
            .IsEquivalentTo([UpdateCrateUnnest], CollectionOrdering.Matching);
        await Assert.That(world.Driver.ReaderCalls).IsEqualTo(1);
        await Assert.That(world.Driver.BatchSizes).IsEmpty();
        await Assert.That(world.Driver.Commits).IsEqualTo(place == StatelessPlace.Outside ? 1 : 0);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(0);
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo([6, 8, 10], CollectionOrdering.Matching);
        await Assert
            .That(world.SliceBinder!.SliceCalls)
            .IsEquivalentTo(
                [
                    "AddSlice<String>(3)",
                    "AddNullableValueSlice<Int32>(3)",
                    "AddSlice<Int32>(3)",
                    "AddSlice<Int32>(3)",
                    "AddSlice<Int32>(3)",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task WriteBatchingNoneSkipsUnnestAndSendsOneCommandPerRow(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.None, unnestUpdates: true);
        await using var session = world.Open();

        await session.UpdateMultiple(api, StatelessInventory.Crates(3));

        await Assert.That(world.Driver.ReaderCalls).IsEqualTo(0);
        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(world.Texts).All().Satisfy(text => text.DoesNotContain("unnest"));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OutOfOrderOrdinalsAttributeFirstUnmatchedEntityInInputOrder(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        // Rows 1 and 3 (0-based) are missing; row 4 returns before rows 0 and 2.
        world.ReturnsOrdinals(5, 1, 3);

        await using var session = world.Open();
        var crates = StatelessInventory.Crates(5);
        var originalVersions = crates.Select(crate => crate.Version).ToArray();

        var failure = await Assert
            .That(async () => await session.UpdateMultiple(api, crates))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.EntityType).IsEqualTo(typeof(Crate));
        await Assert.That(failure.Identifier).IsEqualTo(crates[1].Id);
        await Assert
            .That(crates.Select(crate => crate.Version))
            .IsEquivalentTo(originalVersions, CollectionOrdering.Matching);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DuplicateKeysReturningFewerOrdinalsThrowStaleAndRollBack(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        world.ReturnsOrdinals(1);

        await using var session = world.Open();
        var crate = StatelessInventory.Crates(1)[0];

        var failure = await Assert
            .That(async () => await session.UpdateMultiple(api, [crate, crate]))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.Identifier).IsEqualTo(crate.Id);
        await Assert.That(crate.Version).IsEqualTo(5);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GeneratedVersionConverterFailureAfterReadRollsBackAndLeavesVersionsUnchanged(
        SessionApi api
    )
    {
        var world = new StatelessWorld(
            failsVersions: true,
            batching: WriteBatching.Atomic,
            unnestUpdates: true
        );
        world.ReturnsOrdinalsAndVersions((2L, 200u), (1L, 100u));

        VersionFailures.Arm(VersionStep.ReturnedVersion);

        await using var session = world.Open();

        var totes = new[]
        {
            new Tote(1, "one") { RowVersion = 7 },
            new Tote(2, "two") { RowVersion = 8 },
        };

        await Assert
            .That(async () => await session.UpdateMultiple(api, totes))
            .Throws<FormatException>();

        await Assert
            .That(totes.Select(tote => tote.RowVersion))
            .IsEquivalentTo([7u, 8u], CollectionOrdering.Matching);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task StaleRowTakesPrecedenceOverReturnedVersionConverterFailure(SessionApi api)
    {
        var world = new StatelessWorld(
            failsVersions: true,
            batching: WriteBatching.Atomic,
            unnestUpdates: true
        );
        // Row 1 (0-based) is missing; row 2 returns before row 0 and would fail conversion if run early.
        world.ReturnsOrdinalsAndVersions((3L, 300u), (1L, 100u));

        VersionFailures.Arm(VersionStep.ReturnedVersion);

        await using var session = world.Open();

        var totes = new[]
        {
            new Tote(1, "one") { RowVersion = 1 },
            new Tote(2, "two") { RowVersion = 2 },
            new Tote(3, "three") { RowVersion = 3 },
        };

        var failure = await Assert
            .That(async () => await session.UpdateMultiple(api, totes))
            .Throws<StaleObjectStateException>();

        await Assert.That(failure!.Identifier).IsEqualTo(totes[1].Id);
        await Assert
            .That(totes.Select(tote => tote.RowVersion))
            .IsEquivalentTo([1u, 2u, 3u], CollectionOrdering.Matching);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task MissingReturnedVersionColumnDrainsAllRowsAndReportsDistinctRowCount(
        SessionApi api
    )
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        world.ReturnsOrdinals(2, 1);

        await using var session = world.Open();

        var totes = new[]
        {
            new Tote(1, "one") { RowVersion = 1 },
            new Tote(2, "two") { RowVersion = 2 },
        };

        var failure = await Assert
            .That(async () => await session.UpdateMultiple(api, totes))
            .Throws<NoReturnedVersionException>();

        await Assert.That(failure!.Message).Contains("affected rows: 2");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task MissingReturnedVersionColumnWithFewerOrDuplicateRowsThrowsStaleFirst(
        SessionApi api
    )
    {
        var fewer = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        fewer.ReturnsOrdinals(1);

        await using var fewerSession = fewer.Open();

        var totes = new[]
        {
            new Tote(1, "one") { RowVersion = 1 },
            new Tote(2, "two") { RowVersion = 2 },
        };

        var fewerFailure = await Assert
            .That(async () => await fewerSession.UpdateMultiple(api, totes))
            .Throws<StaleObjectStateException>();

        await Assert.That(fewerFailure!.Identifier).IsEqualTo(totes[1].Id);

        var duplicate = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        duplicate.ReturnsOrdinals(1, 1);

        await using var duplicateSession = duplicate.Open();
        var duplicateFailure = await Assert
            .That(async () => await duplicateSession.UpdateMultiple(api, totes))
            .Throws<StaleObjectStateException>();

        await Assert.That(duplicateFailure!.Identifier).IsEqualTo(totes[1].Id);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ZeroColumnReturnedReaderDrainsAllRowsAndReportsReceivedCount(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        world.Driver.ReaderFor = _ => new ZeroColumnReader(2);

        await using var session = world.Open();

        var totes = new[]
        {
            new Tote(1, "one") { RowVersion = 1 },
            new Tote(2, "two") { RowVersion = 2 },
        };

        var failure = await Assert
            .That(async () => await session.UpdateMultiple(api, totes))
            .Throws<NoReturnedVersionException>();

        await Assert.That(failure!.Message).Contains("affected rows: 2");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ZeroColumnReturnedReaderWithFewerRowsReportsMissingVersionNotStale(
        SessionApi api
    )
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        world.Driver.ReaderFor = _ => new ZeroColumnReader(1);

        await using var session = world.Open();

        var totes = new[]
        {
            new Tote(1, "one") { RowVersion = 1 },
            new Tote(2, "two") { RowVersion = 2 },
        };

        var failure = await Assert
            .That(async () => await session.UpdateMultiple(api, totes))
            .Throws<NoReturnedVersionException>();

        await Assert.That(failure!.Message).Contains("affected rows: 1");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OutOfOrderGeneratedVersionsAreWrittenBackToMatchingInputRows(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        world.ReturnsOrdinalsAndVersions((3L, 300u), (1L, 100u), (2L, 200u));

        await using var session = world.Open();

        var totes = new[]
        {
            new Tote(1, "one") { RowVersion = 1 },
            new Tote(2, "two") { RowVersion = 2 },
            new Tote(3, "three") { RowVersion = 3 },
        };

        await session.UpdateMultiple(api, totes);

        await Assert
            .That(totes.Select(tote => tote.RowVersion))
            .IsEquivalentTo([100u, 200u, 300u], CollectionOrdering.Matching);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DuplicateReturnedOrdinalsOnVersionReturningUpdateFailStatementAndRollBack(
        SessionApi api
    )
    {
        using var capture = new ActivityCapture();
        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        var reader = new CountingOrdinalVersionReader((1L, 100u), (1L, 200u), (2L, 300u));

        world.Driver.ReaderFor = _ => reader;

        await using var session = world.Open();

        var totes = new[]
        {
            new Tote(1, "one") { RowVersion = 1 },
            new Tote(2, "two") { RowVersion = 2 },
        };

        await Assert
            .That(async () => await session.UpdateMultiple(api, totes))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("duplicate ordinal 1");

        await Assert
            .That(totes.Select(tote => tote.RowVersion))
            .IsEquivalentTo([1u, 2u], CollectionOrdering.Matching);
        await Assert.That(reader.Reads).IsEqualTo(2);
        await Assert.That(reader.Disposed).IsTrue();
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(capture.Statements).HasSingleItem();
        await Assert.That(capture.Statements[0].Status).IsEqualTo(ActivityStatusCode.Error);
    }

    [Test]
    public async Task ColumnSliceLeaseReturnsRemainingSlotsAndSlotArrayWhenReturnerThrows()
    {
        var sameSlotsReused = false;
        var allCleared = false;
        var returnedCounts = Array.Empty<int>();
        Exception? thrown = null;
        Exception? expected = null;

        var thread = new Thread(() =>
        {
            var slots = ArrayPool<(Array Buffer, Action<Array, int> Returner)>.Shared.Rent(3);
            var returned = new int[3];
            var boom = new InvalidOperationException("returner failed");

            expected = boom;

            slots[0] = (new int[1], (_, _) =>
            {
                returned[0]++;
                throw boom;
            });

            slots[1] = (new int[1], (_, _) => returned[1]++);
            slots[2] = (new int[1], (_, _) => returned[2]++);

            var lease = new ColumnSliceLease(slots, slotCount: 3, rowCount: 1);

            try
            {
                lease.Dispose();
            }
            catch (Exception failure)
            {
                thrown = failure;
            }

            var reacquired = ArrayPool<(Array Buffer, Action<Array, int> Returner)>.Shared.Rent(3);

            try
            {
                sameSlotsReused = ReferenceEquals(reacquired, slots);
                allCleared =
                    reacquired[0].Buffer is null
                    && reacquired[1].Buffer is null
                    && reacquired[2].Buffer is null;
                returnedCounts = returned;
            }
            finally
            {
                ArrayPool<(Array Buffer, Action<Array, int> Returner)>.Shared.Return(
                    reacquired,
                    clearArray: false
                );
            }
        });

        thread.Start();
        thread.Join();

        await Assert.That(thrown).IsSameReferenceAs(expected);
        await Assert.That(returnedCounts).IsEquivalentTo([1, 1, 1], CollectionOrdering.Matching);
        await Assert.That(sameSlotsReused).IsTrue();
        await Assert.That(allCleared).IsTrue();
    }

    [Test]
    public async Task ColumnSliceLeaseAggregatesMultipleReturnerFailuresAndReturnsAllSlots()
    {
        var sameSlotsReused = false;
        var allCleared = false;
        var returnedCounts = Array.Empty<int>();
        Exception? thrown = null;
        Exception? first = null;
        Exception? second = null;

        var thread = new Thread(() =>
        {
            var slots = ArrayPool<(Array Buffer, Action<Array, int> Returner)>.Shared.Rent(3);
            var returned = new int[3];
            var firstFailure = new InvalidOperationException("first returner failed");
            var secondFailure = new InvalidOperationException("second returner failed");

            first = firstFailure;
            second = secondFailure;

            slots[0] = (new int[1], (_, _) =>
            {
                returned[0]++;
                throw firstFailure;
            });

            slots[1] = (new int[1], (_, _) => returned[1]++);

            slots[2] = (new int[1], (_, _) =>
            {
                returned[2]++;
                throw secondFailure;
            });

            var lease = new ColumnSliceLease(slots, slotCount: 3, rowCount: 1);

            try
            {
                lease.Dispose();
            }
            catch (Exception failure)
            {
                thrown = failure;
            }

            var reacquired = ArrayPool<(Array Buffer, Action<Array, int> Returner)>.Shared.Rent(3);

            try
            {
                sameSlotsReused = ReferenceEquals(reacquired, slots);
                allCleared =
                    reacquired[0].Buffer is null
                    && reacquired[1].Buffer is null
                    && reacquired[2].Buffer is null;
                returnedCounts = returned;
            }
            finally
            {
                ArrayPool<(Array Buffer, Action<Array, int> Returner)>.Shared.Return(
                    reacquired,
                    clearArray: false
                );
            }
        });

        thread.Start();
        thread.Join();

        var aggregate = await Assert.That(thrown).IsTypeOf<AggregateException>();

        await Assert
            .That(aggregate!.InnerExceptions)
            .IsEquivalentTo([first!, second!], CollectionOrdering.Matching);
        await Assert.That(returnedCounts).IsEquivalentTo([1, 1, 1], CollectionOrdering.Matching);
        await Assert.That(sameSlotsReused).IsTrue();
        await Assert.That(allCleared).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task TenantMutationOnLaterRowFailsBeforeSendAndLeavesUserTransactionCommittable(
        SessionApi api
    )
    {
        var world = new StatelessWorld(
            tenanted: true,
            batching: WriteBatching.Atomic,
            unnestUpdates: true
        );
        await using var scene = await StatelessScene.Open(
            world,
            StatelessPlace.OwnTransaction,
            api
        );

        var pallets = new[] { new Pallet(1, "one"), new Pallet(2, "two") };
        var tenant = StatelessWorld.Tenant;

        world.Driver.BeforeCommandCreation = () =>
        {
            pallets[0].Tenant = tenant;
            pallets[1].Tenant = StatelessWorld.Foreign;
        };

        await Assert
            .That(async () => await scene.Session.UpdateMultiple(api, pallets))
            .Throws<TenantMismatchException>()
            .WithMessageContaining("during write binding");

        await Assert.That(world.Texts).IsEmpty();
        await Assert.That(world.Driver.ReaderCalls).IsEqualTo(0);
        await scene.AssertSettled(new Settled(SessionState.Open, RollbackOnly: false), api);
        await Assert.That(world.Driver.Commits).IsEqualTo(1);
    }

    [Test]
    [MatrixDataSource]
    public async Task DriverArrayRejectionFallsBackToBatchMemoizesAndEmitsNoFailedStatementEvent(
        [Matrix(typeof(InvalidCastException), typeof(NotSupportedException))] Type errorType,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction)] StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        using var capture = new ActivityCapture();
        var log = new CapturedLog();
        var world = new StatelessWorld(
            batching: WriteBatching.Atomic,
            unnestUpdates: true,
            diagnostics: new SessionDiagnostics { LoggerFactory = log }
        );

        world.Driver.ReaderFor = _ =>
        {
            throw errorType == typeof(InvalidCastException)
                ? new InvalidCastException("Arrays not enabled.")
                : new NotSupportedException("Arrays not supported.");
        };

        await using var scene = await StatelessScene.Open(world, place, api);
        var first = StatelessInventory.Crates(2);

        await scene.Session.UpdateMultiple(api, first);

        // First call attempted column-array update once, fell back to batch of 2.
        await Assert.That(world.Driver.ReaderCalls).IsEqualTo(1);
        await Assert.That(world.Driver.BatchSizes).IsEquivalentTo([2], CollectionOrdering.Matching);
        await Assert
            .That(first.Select(crate => crate.Version))
            .IsEquivalentTo([6, 8], CollectionOrdering.Matching);

        // Second call on the same factory/data source skips column-array update (memoized).
        var second = StatelessInventory.Crates(2);

        await scene.Session.UpdateMultiple(api, second);

        await Assert.That(world.Driver.ReaderCalls).IsEqualTo(1);
        await Assert
            .That(world.Driver.BatchSizes)
            .IsEquivalentTo([2, 2], CollectionOrdering.Matching);

        // Exact activity sequence: canceled attempt (Unset) + two fallback BATCH UPDATEs.
        await Assert
            .That(capture.Statements.Select(activity => activity.DisplayName))
            .IsEquivalentTo(
                ["UPDATE", "BATCH UPDATE", "BATCH UPDATE"],
                CollectionOrdering.Matching
            );
        await Assert
            .That(capture.Statements.Select(activity => activity.Status))
            .All()
            .Satisfy(status => status.IsNotEqualTo(ActivityStatusCode.Error));
        await Assert.That(capture.Statements[1].GetTagItem("db.operation.batch.size")).IsEqualTo(2);
        await Assert.That(capture.Statements[2].GetTagItem("db.operation.batch.size")).IsEqualTo(2);

        // Zero error log entries for the cancelled attempt; only the 4 fallback batch statements log.
        await Assert.That(log.Entries.Where(entry => entry.Level >= LogLevel.Error)).IsEmpty();
        await Assert
            .That(log.WithEvent(TorporDiagnostics.BatchStatementExecutedEventId))
            .Count()
            .IsEqualTo(4);
        await Assert.That(log.WithEvent(TorporDiagnostics.StatementExecutedEventId)).IsEmpty();
    }

    [Test]
    public async Task DisablingColumnArrayUpdateIsScopedPerDataSource()
    {
        var statements = new EntityStatements(
            EntityShape.Create(TableName.From("items"), ["id", "name"], ["id"]),
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional,
            columnDefinitions:
            [
                new ColumnDefinition("id", typeof(int), isNullable: false),
                new ColumnDefinition("name", typeof(string), isNullable: false),
            ]
        );

        await using var withoutArrays = new ScriptedDataSource(new ScriptedDriver());
        await using var withArrays = new ScriptedDataSource(new ScriptedDriver());

        statements.DisableColumnArrayUpdateFor(withoutArrays);

        await Assert.That(statements.IsColumnArrayUpdateDisabledFor(withoutArrays)).IsTrue();
        await Assert.That(statements.IsColumnArrayUpdateDisabledFor(withArrays)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EntitiesWithByteOrSByteColumnsReportUnsupportedAndFallBackToBatch(
        SessionApi api
    )
    {
        await Assert
            .That(SupportsSlices<ByteTagPersistence, ByteTag, int, ByteTagSnapshot>())
            .IsFalse();
        await Assert
            .That(SupportsSlices<SByteTagPersistence, SByteTag, int, SByteTagSnapshot>())
            .IsFalse();

        var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);
        await using var session = world.Open();

        await session.UpdateMultiple(api, [new ByteTag(1, 10), new ByteTag(2, 20)]);
        await session.UpdateMultiple(api, [new SByteTag(1, -5), new SByteTag(2, 5)]);

        await Assert.That(world.Driver.ReaderCalls).IsEqualTo(0);
        await Assert
            .That(world.Driver.BatchSizes)
            .IsEquivalentTo([2, 2], CollectionOrdering.Matching);
    }

    [Test]
    public async Task ColumnArraySyntaxFactoriesRejectInvalidArguments()
    {
        var id = ColumnReference.Named("id");
        var version = ColumnReference.Named("version");
        var name = ColumnReference.Named("name");
        var key = ColumnArrayUpdateColumn.Of(id);

        await Assert
            .That(() => ColumnArrayUpdateColumn.Of(id, default(DatabaseTypeName)))
            .Throws<ArgumentException>();

        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [ColumnArrayUpdateColumn.Of(name)],
                    [key],
                    nextVersionColumn: version,
                    versionColumn: null
                )
            )
            .Throws<ArgumentException>();

        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [],
                    [key],
                    touchedKeyColumn: name,
                    versionColumn: version
                )
            )
            .Throws<ArgumentException>();

        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [ColumnArrayUpdateColumn.Of(name)],
                    [key],
                    touchedKeyColumn: id,
                    versionColumn: version
                )
            )
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task SliceRentalsClearAndReturnPartialBuffersOnFailure()
    {
        var sameBufferReused = false;
        var allCleared = false;

        // Fresh thread gives an isolated TLS ArrayPool bucket so we never read a returned buffer
        // without first re-acquiring it.
        var thread = new Thread(() =>
        {
            var rentals = new ColumnSliceRentals(sliceCount: 2, rowCount: 3);
            var rented = Array.Empty<string?>();

            try
            {
                rented = rentals.Rent<string?>(3);
                rented[0] = "alpha";
                rented[1] = "beta";
                rented[2] = "gamma";

                throw new InvalidOperationException("mid-population failure");
            }
            catch (InvalidOperationException)
            {
                rentals.Dispose();
            }

            // Calling Dispose again is safe and idempotent.
            rentals.Dispose();

            var reacquired = ArrayPool<string?>.Shared.Rent(3);

            try
            {
                sameBufferReused = ReferenceEquals(reacquired, rented);
                allCleared =
                    reacquired[0] is null && reacquired[1] is null && reacquired[2] is null;
            }
            finally
            {
                ArrayPool<string?>.Shared.Return(reacquired, clearArray: false);
            }
        });

        thread.Start();
        thread.Join();

        await Assert.That(sameBufferReused).IsTrue();
        await Assert.That(allCleared).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SliceBindingFailureDisposesPartialRentalsBeforeSendAndClearsBuffers(
        SessionApi api
    )
    {
        var sameBufferReused = false;
        var allCleared = false;
        Exception? thrown = null;
        var readerCalls = -1;
        var commits = -1;

        var thread = new Thread(() =>
        {
            var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);

            world.SliceBinder!.FailsOnSlice = 2;

            using var session = world.Open();
            var crates = StatelessInventory.Crates(3);

            try
            {
                session.UpdateMultiple(api, crates).AsTask().GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                thrown = ex;
            }

            readerCalls = world.Driver.ReaderCalls;
            commits = world.Driver.Commits;

            var capturedStrings = (string?[])world.SliceBinder.CapturedArrays[0];
            var reacquired = ArrayPool<string?>.Shared.Rent(3);

            try
            {
                sameBufferReused = ReferenceEquals(reacquired, capturedStrings);
                allCleared =
                    reacquired[0] is null && reacquired[1] is null && reacquired[2] is null;
            }
            finally
            {
                ArrayPool<string?>.Shared.Return(reacquired, clearArray: false);
            }
        });

        thread.Start();
        thread.Join();

        await Assert.That(thrown).IsTypeOf<FormatException>();
        await Assert.That(readerCalls).IsEqualTo(0);
        await Assert.That(commits).IsEqualTo(0);
        await Assert.That(sameBufferReused).IsTrue();
        await Assert.That(allCleared).IsTrue();
    }

    [Test]
    public async Task CompletedColumnArrayUpdateClearsAndReturnsRentedReferenceSlice()
    {
        var sameBufferReused = false;
        var allCleared = false;

        // Run synchronously on a dedicated thread so TLS ArrayPool re-acquisition sees the exact
        // buffer returned by ColumnSliceLease.Dispose() (async ConfigureAwait(false) may dispose on
        // a different thread-pool thread).
        var thread = new Thread(() =>
        {
            var world = new StatelessWorld(batching: WriteBatching.Atomic, unnestUpdates: true);

            world.ReturnsOrdinals(1, 2, 3);

            using var session = world.Open();

            session.UpdateMultiple(StatelessInventory.Crates(3));

            var capturedStrings = (string?[])world.SliceBinder!.CapturedArrays[0];
            var reacquired = ArrayPool<string?>.Shared.Rent(3);

            try
            {
                sameBufferReused = ReferenceEquals(reacquired, capturedStrings);
                allCleared =
                    reacquired[0] is null && reacquired[1] is null && reacquired[2] is null;
            }
            finally
            {
                ArrayPool<string?>.Shared.Return(reacquired, clearArray: false);
            }
        });

        thread.Start();
        thread.Join();

        await Assert.That(sameBufferReused).IsTrue();
        await Assert.That(allCleared).IsTrue();
    }

    private static bool SupportsSlices<TPersistence, TEntity, TId, TSnapshot>()
        where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
        where TEntity : class
        where TId : notnull, IEquatable<TId>
        where TSnapshot : struct => TPersistence.SupportsUpdateSlices;

    private sealed class ZeroColumnReader(int rowCount) : DbDataReader
    {
        private readonly int _total = rowCount;

        private int _remaining = rowCount;

        public override int FieldCount => 0;

        public override int Depth => 0;

        public override bool HasRows => _total > 0;

        public override bool IsClosed => false;

        public override int RecordsAffected => -1;

        public override object this[int ordinal] => throw new NotSupportedException();

        public override object this[string name] => throw new NotSupportedException();

        public override bool Read()
        {
            if (_remaining <= 0)
            {
                return false;
            }

            _remaining--;

            return true;
        }

        public override Task<bool> ReadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Read());

        public override bool NextResult() => false;

        public override bool GetBoolean(int ordinal) => throw new NotSupportedException();

        public override byte GetByte(int ordinal) => throw new NotSupportedException();

        public override long GetBytes(
            int ordinal,
            long dataOffset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => throw new NotSupportedException();

        public override char GetChar(int ordinal) => throw new NotSupportedException();

        public override long GetChars(
            int ordinal,
            long dataOffset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => throw new NotSupportedException();

        public override string GetDataTypeName(int ordinal) => throw new NotSupportedException();

        public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();

        public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

        public override double GetDouble(int ordinal) => throw new NotSupportedException();

        public override Type GetFieldType(int ordinal) => throw new NotSupportedException();

        public override float GetFloat(int ordinal) => throw new NotSupportedException();

        public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

        public override short GetInt16(int ordinal) => throw new NotSupportedException();

        public override int GetInt32(int ordinal) => throw new NotSupportedException();

        public override long GetInt64(int ordinal) => throw new NotSupportedException();

        public override string GetName(int ordinal) => throw new NotSupportedException();

        public override int GetOrdinal(string name) => throw new NotSupportedException();

        public override string GetString(int ordinal) => throw new NotSupportedException();

        public override object GetValue(int ordinal) => throw new NotSupportedException();

        public override int GetValues(object[] values) => 0;

        public override bool IsDBNull(int ordinal) => throw new NotSupportedException();

        public override IEnumerator GetEnumerator() => new DbEnumerator(this);
    }

    private sealed class CountingOrdinalVersionReader(params (long Ordinal, uint Version)[] rows)
        : DbDataReader
    {
        private int _index = -1;

        public int Reads { get; private set; }

        public bool Disposed { get; private set; }

        public override int FieldCount => 2;

        public override int Depth => 0;

        public override bool HasRows => rows.Length > 0;

        public override bool IsClosed => Disposed;

        public override int RecordsAffected => -1;

        public override object this[int ordinal] => GetValue(ordinal);

        public override object this[string name] => throw new NotSupportedException();

        public override bool Read()
        {
            var next = _index + 1;

            if (next >= rows.Length)
            {
                return false;
            }

            _index = next;
            Reads++;

            return true;
        }

        public override Task<bool> ReadAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Read());

        public override bool NextResult() => false;

        public override long GetInt64(int ordinal) =>
            ordinal == 0
                ? rows[_index].Ordinal
                : throw new ArgumentOutOfRangeException(nameof(ordinal));

        public override T GetFieldValue<T>(int ordinal) =>
            ordinal == 1 && typeof(T) == typeof(uint)
                ? (T)(object)rows[_index].Version
                : throw new NotSupportedException();

        public override object GetValue(int ordinal) =>
            ordinal switch
            {
                0 => rows[_index].Ordinal,
                1 => rows[_index].Version,
                _ => throw new ArgumentOutOfRangeException(nameof(ordinal)),
            };

        public override int GetValues(object[] values) => throw new NotSupportedException();

        public override bool GetBoolean(int ordinal) => throw new NotSupportedException();

        public override byte GetByte(int ordinal) => throw new NotSupportedException();

        public override long GetBytes(
            int ordinal,
            long dataOffset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => throw new NotSupportedException();

        public override char GetChar(int ordinal) => throw new NotSupportedException();

        public override long GetChars(
            int ordinal,
            long dataOffset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => throw new NotSupportedException();

        public override string GetDataTypeName(int ordinal) => throw new NotSupportedException();

        public override DateTime GetDateTime(int ordinal) => throw new NotSupportedException();

        public override decimal GetDecimal(int ordinal) => throw new NotSupportedException();

        public override double GetDouble(int ordinal) => throw new NotSupportedException();

        public override Type GetFieldType(int ordinal) =>
            ordinal == 0 ? typeof(long) : typeof(uint);

        public override float GetFloat(int ordinal) => throw new NotSupportedException();

        public override Guid GetGuid(int ordinal) => throw new NotSupportedException();

        public override short GetInt16(int ordinal) => throw new NotSupportedException();

        public override int GetInt32(int ordinal) => throw new NotSupportedException();

        public override string GetName(int ordinal) => ordinal == 0 ? "ord" : "version";

        public override int GetOrdinal(string name) => throw new NotSupportedException();

        public override string GetString(int ordinal) => throw new NotSupportedException();

        public override bool IsDBNull(int ordinal) => false;

        public override IEnumerator GetEnumerator() => new DbEnumerator(this);

        protected override void Dispose(bool disposing)
        {
            Disposed = true;

            base.Dispose(disposing);
        }
    }
}
