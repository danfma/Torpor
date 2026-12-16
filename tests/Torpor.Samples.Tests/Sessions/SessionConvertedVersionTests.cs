using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.RowVersions;
using Torpor.Samples.Tests.Sessions.Fakes;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// Converted and nullable versions over the fake database (ADR-0030, Decisions 3 to 5): generated
/// <c>xmin</c> and counter versions, initial seed, accepted-only writes to the member, checked
/// predicates, <c>LockMode.Force</c>, <c>EntityRefresh</c>, and stale failure when null.
/// </summary>
public sealed class SessionConvertedVersionTests
{
    private const uint HighXmin = 4_000_000_000;

    private const string InsertStampedNote =
        "INSERT INTO \"stamped_notes\" (\"id\", \"body\") VALUES ($1, $2) RETURNING \"xmin\"";

    private const string UpdateStampedNote =
        "UPDATE \"stamped_notes\" SET \"body\" = $1 WHERE \"id\" = $2 AND \"xmin\" = $3 RETURNING \"xmin\"";

    private const string DeleteStampedNote =
        "DELETE FROM \"stamped_notes\" WHERE \"id\" = $1 AND \"xmin\" = $2";

    private const string InsertRevisionNote =
        "INSERT INTO \"revision_notes\" (\"id\", \"body\", \"revision\") VALUES ($1, $2, $3)";

    private const string UpdateRevisionNote =
        "UPDATE \"revision_notes\" SET \"body\" = $1, \"revision\" = $2 WHERE \"id\" = $3 AND \"revision\" = $4";

    private const string ForceRevisionNote =
        "UPDATE \"revision_notes\" SET \"revision\" = $1 WHERE \"id\" = $2 AND \"revision\" = $3";

    private const string DeleteRevisionNote =
        "DELETE FROM \"revision_notes\" WHERE \"id\" = $1 AND \"revision\" = $2";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GeneratedNullableConvertedInsertFillsMemberOnlyAfterAcceptedFlush(
        SessionApi api
    )
    {
        var failingScenario = Scenario();
        var failed = new StampedNote(Id, "failed");

        failingScenario.Database.ReturnsVersions(HighXmin);
        failingScenario.Database.FailsCommand();

        await using (var session = failingScenario.Factory.OpenSession())
        {
            session.Add(failed);

            await Assert
                .That(async () => await session.Flush(api))
                .Throws<InvalidOperationException>();

            await Assert.That(failed.Version).IsNull();
        }

        var scenario = Scenario();
        var note = new StampedNote(Id, "saved");

        scenario.Database.ReturnsVersions(HighXmin);

        await using (var session = scenario.Factory.OpenSession())
        {
            session.Add(note);
            await Assert.That(note.Version).IsNull();

            await session.Flush(api);

            var insert = scenario.Database.Commands.Single();

            await Assert.That(insert.Sql).IsEqualTo(InsertStampedNote);
            await Assert.That(insert.ParameterText).IsEqualTo($"Guid:{Id} | String:saved");
            await Assert.That(note.Version).IsEqualTo(new RowVersion(HighXmin));
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GeneratedNullableConvertedUpdateBindsInt4BitsAndUpdatesMember(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([("id", Id), ("body", "initial"), ("xmin", HighXmin)]);

        await using var session = scenario.Factory.OpenSession();
        var note = (await session.Get<StampedNote, Guid>(api, Id))!;

        await Assert.That(note.Version).IsEqualTo(new RowVersion(HighXmin));

        note.Edit("edited");
        scenario.Database.ReturnsVersions(HighXmin + 1);
        await session.Flush(api);

        var update = scenario.Database.Commands[1];

        await Assert.That(update.Sql).IsEqualTo(UpdateStampedNote);
        await Assert
            .That(update.ParameterText)
            .IsEqualTo($"String:edited | Guid:{Id} | Int32:{unchecked((int)HighXmin)}");
        await Assert.That(note.Version).IsEqualTo(new RowVersion(HighXmin + 1));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GeneratedNullableVersionWhenNullBindsNullAndRefusesRowMatch(SessionApi api)
    {
        var scenario = Scenario();

        await using (var session = scenario.Factory.OpenSession())
        {
            var unseen = new StampedNote(Id, "unseen");

            scenario.Database.AffectsRows(0);
            session.Delete(unseen);

            await Assert
                .That(async () => await session.Flush(api))
                .Throws<StaleObjectStateException>();

            var delete = scenario.Database.Commands.Single();

            await Assert.That(delete.Sql).IsEqualTo(DeleteStampedNote);
            await Assert.That(delete.ParameterText).IsEqualTo($"Guid:{Id} | Int32:NULL");
        }

        // Even if both the tracked member and the queried row report NULL, MatchesRowVersion is false.
        var matchScenario = Scenario();

        matchScenario.Database.ReturnsRow([("id", Id), ("body", "null-ver"), ("xmin", null)]);

        await using (var session = matchScenario.Factory.OpenSession())
        {
            var loaded = (await session.Get<StampedNote, Guid>(api, Id))!;

            await Assert.That(loaded.Version).IsNull();

            await using var transaction = await session.Begin(api);

            matchScenario.Database.ReturnsRow([("id", Id), ("body", "null-ver"), ("xmin", null)]);

            await Assert
                .That(async () =>
                    await List(session.Query<StampedNote>().SetLockMode(LockMode.Upgrade), api)
                )
                .Throws<StaleObjectStateException>();

            await Assert.That(loaded.Version).IsNull();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GeneratedNullableConvertedVersionSupportsRefresh(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([("id", Id), ("body", "stored"), ("xmin", HighXmin)]);

        await using var session = scenario.Factory.OpenSession();
        session.FlushMode = FlushMode.Manual;

        var note = (await session.Get<StampedNote, Guid>(api, Id))!;

        note.Edit("pending");
        scenario.Database.ReturnsRow([("id", Id), ("body", "server"), ("xmin", HighXmin + 5)]);

        await session
            .CreateSQLQuery($"SELECT id, body, xmin FROM stamped_notes")
            .AddEntity<StampedNote>(EntityRefresh.Version)
            .UniqueResult(api);

        await Assert.That(note.Version).IsEqualTo(new RowVersion(HighXmin + 5));
        await Assert.That(note.Body).IsEqualTo("pending");

        scenario.Database.ReturnsRow([("id", Id), ("body", "reloaded"), ("xmin", HighXmin + 9)]);

        await session
            .CreateSQLQuery($"SELECT id, body, xmin FROM stamped_notes")
            .AddEntity<StampedNote>(EntityRefresh.Full)
            .UniqueResult(api);

        await Assert.That(note.Version).IsEqualTo(new RowVersion(HighXmin + 9));
        await Assert.That(note.Body).IsEqualTo("reloaded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NullableConvertedCounterSeedsOneOnAcceptedInsertAndAdvancesInProviderSpace(
        SessionApi api
    )
    {
        var scenario = Scenario();
        var note = new RevisionNote(Id, "draft");

        await using var session = scenario.Factory.OpenSession();

        session.Add(note);
        await Assert.That(note.Revision).IsNull();

        await session.Flush(api);

        var insert = scenario.Database.Commands[0];

        await Assert.That(insert.Sql).IsEqualTo(InsertRevisionNote);
        await Assert.That(insert.ParameterText).IsEqualTo($"Guid:{Id} | String:draft | Int64:1");
        await Assert.That(note.Revision).IsEqualTo(new Revision(1));

        note.Edit("edited");
        await session.Flush(api);

        var update = scenario.Database.Commands[1];

        await Assert.That(update.Sql).IsEqualTo(UpdateRevisionNote);
        await Assert
            .That(update.ParameterText)
            .IsEqualTo($"String:edited | Int64:2 | Guid:{Id} | Int64:1");
        await Assert.That(note.Revision).IsEqualTo(new Revision(2));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NullableConvertedCounterStaysNullOnFailedFlushAndRetriesCleanly(
        SessionApi api
    )
    {
        var scenario = Scenario();
        var note = new RevisionNote(Id, "draft");
        var second = new RevisionNote(Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff"), "next");

        scenario.Database.FailsCommand();

        await using var session = scenario.Factory.OpenSession();

        session.Add(note);
        session.Add(second);

        await Assert.That(async () => await session.Flush(api)).Throws<InvalidOperationException>();

        await Assert.That(note.Revision).IsNull();
        await Assert.That(second.Revision).IsNull();

        await session.Flush(api);

        await Assert.That(note.Revision).IsEqualTo(new Revision(1));
        await Assert.That(second.Revision).IsEqualTo(new Revision(1));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NullableConvertedCounterPreservesExplicitInitialValue(SessionApi api)
    {
        var scenario = Scenario();
        var note = new RevisionNote(Id, "preset", new Revision(5));

        await using var session = scenario.Factory.OpenSession();

        session.Add(note);
        await session.Flush(api);

        var insert = scenario.Database.Commands.Single();

        await Assert.That(insert.Sql).IsEqualTo(InsertRevisionNote);
        await Assert.That(insert.ParameterText).IsEqualTo($"Guid:{Id} | String:preset | Int64:5");
        await Assert.That(note.Revision).IsEqualTo(new Revision(5));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NullableConvertedCounterWhenNullIsStaleForUpdateDeleteForceAndRowMatch(
        SessionApi api
    )
    {
        // Delete of unseen entity with null version binds NULL and fails with StaleObjectStateException.
        var deleteScenario = Scenario();

        await using (var session = deleteScenario.Factory.OpenSession())
        {
            deleteScenario.Database.AffectsRows(0);
            session.Delete(new RevisionNote(Id, "unseen", revision: null));

            await Assert
                .That(async () => await session.Flush(api))
                .Throws<StaleObjectStateException>();

            var delete = deleteScenario.Database.Commands.Single();

            await Assert.That(delete.Sql).IsEqualTo(DeleteRevisionNote);
            await Assert.That(delete.ParameterText).IsEqualTo($"Guid:{Id} | Int64:NULL");
        }

        // Update, LockMode.Force, and MatchesRowVersion on an entity loaded from a NULL revision row.
        var updateScenario = Scenario();

        updateScenario.Database.ReturnsRow([("id", Id), ("body", "null-rev"), ("revision", null)]);

        await using (var session = updateScenario.Factory.OpenSession())
        {
            var loaded = (await session.Get<RevisionNote, Guid>(api, Id))!;

            await Assert.That(loaded.Revision).IsNull();

            loaded.Edit("updated");
            updateScenario.Database.AffectsRows(0);

            await Assert
                .That(async () => await session.Flush(api))
                .Throws<StaleObjectStateException>();

            var update = updateScenario.Database.Commands[1];

            await Assert.That(update.Sql).IsEqualTo(UpdateRevisionNote);
            await Assert
                .That(update.ParameterText)
                .IsEqualTo($"String:updated | Int64:NULL | Guid:{Id} | Int64:NULL");
        }

        var lockScenario = Scenario();

        lockScenario.Database.ReturnsRow([("id", Id), ("body", "null-rev"), ("revision", null)]);

        await using (var session = lockScenario.Factory.OpenSession())
        {
            var loaded = (await session.Get<RevisionNote, Guid>(api, Id))!;

            await using var transaction = await session.Begin(api);

            lockScenario.Database.AffectsRows(0);

            await Assert
                .That(async () => await session.Lock(api, loaded, LockMode.Force))
                .Throws<StaleObjectStateException>();

            var force = lockScenario.Database.Commands[1];

            await Assert.That(force.Sql).IsEqualTo(ForceRevisionNote);
            await Assert
                .That(force.ParameterText)
                .IsEqualTo($"Int64:NULL | Guid:{Id} | Int64:NULL");

            await transaction.Rollback(api);
        }

        var matchScenario = Scenario();

        matchScenario.Database.ReturnsRow([("id", Id), ("body", "null-rev"), ("revision", null)]);

        await using (var session = matchScenario.Factory.OpenSession())
        {
            var loaded = (await session.Get<RevisionNote, Guid>(api, Id))!;

            await using var transaction = await session.Begin(api);

            matchScenario.Database.ReturnsRow([
                ("id", Id),
                ("body", "null-rev"),
                ("revision", null),
            ]);

            await Assert
                .That(async () =>
                    await List(session.Query<RevisionNote>().SetLockMode(LockMode.Upgrade), api)
                )
                .Throws<StaleObjectStateException>();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NullableConvertedCounterSupportsRefresh(SessionApi api)
    {
        var scenario = Scenario();

        scenario.Database.ReturnsRow([("id", Id), ("body", "stored"), ("revision", 3L)]);

        await using var session = scenario.Factory.OpenSession();
        session.FlushMode = FlushMode.Manual;

        var note = (await session.Get<RevisionNote, Guid>(api, Id))!;

        note.Edit("pending");
        scenario.Database.ReturnsRow([("id", Id), ("body", "server"), ("revision", 8L)]);

        await session
            .CreateSQLQuery($"SELECT id, body, revision FROM revision_notes")
            .AddEntity<RevisionNote>(EntityRefresh.Version)
            .UniqueResult(api);

        await Assert.That(note.Revision).IsEqualTo(new Revision(8));
        await Assert.That(note.Body).IsEqualTo("pending");

        scenario.Database.ReturnsRow([("id", Id), ("body", "reloaded"), ("revision", 12L)]);

        await session
            .CreateSQLQuery($"SELECT id, body, revision FROM revision_notes")
            .AddEntity<RevisionNote>(EntityRefresh.Full)
            .UniqueResult(api);

        await Assert.That(note.Revision).IsEqualTo(new Revision(12));
        await Assert.That(note.Body).IsEqualTo("reloaded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UnconvertedNullableCounterAndGeneratedVersionsHandleInsertFailureAndUpdate(
        SessionApi api
    )
    {
        var counterFail = Scenario();
        var failedCounter = new OptionalCounterNote(Id, "fail");

        counterFail.Database.FailsCommand();

        await using (var session = counterFail.Factory.OpenSession())
        {
            session.Add(failedCounter);

            await Assert
                .That(async () => await session.Flush(api))
                .Throws<InvalidOperationException>();

            await Assert.That(failedCounter.Version).IsNull();
        }

        var counterScenario = Scenario();
        var counter = new OptionalCounterNote(Id, "first");

        await using (var session = counterScenario.Factory.OpenSession())
        {
            session.Add(counter);
            await session.Flush(api);

            await Assert.That(counter.Version).IsEqualTo(1);
            await Assert
                .That(counterScenario.Database.Commands[0].ParameterText)
                .IsEqualTo($"Guid:{Id} | String:first | Int32:1");

            counter.Edit("second");
            await session.Flush(api);

            await Assert.That(counter.Version).IsEqualTo(2);
            await Assert
                .That(counterScenario.Database.Commands[1].ParameterText)
                .IsEqualTo($"String:second | Int32:2 | Guid:{Id} | Int32:1");
        }

        var xminFail = Scenario();
        var failedXmin = new OptionalXminNote(Id, "fail");

        xminFail.Database.ReturnsVersions(HighXmin);
        xminFail.Database.FailsCommand();

        await using (var session = xminFail.Factory.OpenSession())
        {
            session.Add(failedXmin);

            await Assert
                .That(async () => await session.Flush(api))
                .Throws<InvalidOperationException>();

            await Assert.That(failedXmin.RowVersion).IsNull();
        }

        var xminScenario = Scenario();
        var xminNote = new OptionalXminNote(Id, "first");

        xminScenario.Database.ReturnsVersions(HighXmin, HighXmin + 1);

        await using (var session = xminScenario.Factory.OpenSession())
        {
            session.Add(xminNote);
            await session.Flush(api);

            await Assert.That(xminNote.RowVersion).IsEqualTo(HighXmin);

            xminNote.Edit("second");
            await session.Flush(api);

            await Assert
                .That(xminScenario.Database.Commands[1].ParameterText)
                .IsEqualTo($"String:second | Guid:{Id} | Int32:{unchecked((int)HighXmin)}");
            await Assert.That(xminNote.RowVersion).IsEqualTo(HighXmin + 1);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CounterConverterFailureOnUpdateSendsNoSqlAndLeavesSessionUsable(
        SessionApi api
    )
    {
        var scenario = EdgeScenario();

        scenario.Database.ReturnsRow([("id", Id), ("body", "initial"), ("version", 2)]);

        await using var session = scenario.Factory.OpenSession();
        var note = (await session.Get<CappedNote, Guid>(api, Id))!;

        await Assert.That(note.Version).IsEqualTo(new CappedRevision(2));

        note.Edit("edited");

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<ArgumentOutOfRangeException>();

        // Preparation threw before SQL: only the initial SELECT ran, the session stays open, and Clear works.
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(note.Version).IsEqualTo(new CappedRevision(2));
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        session.Clear();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NullableCounterConverterFailureOnSeedSendsNoSqlAndLeavesSessionUsable(
        SessionApi api
    )
    {
        var scenario = EdgeScenario();
        var note = new RejectSeedNote(Id, "draft");

        await using var session = scenario.Factory.OpenSession();

        session.Add(note);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<ArgumentOutOfRangeException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(note.Version).IsNull();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        session.Clear();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GeneratedVersionConverterFailureInTransactionRejectsFlushBeforeCommit(
        SessionApi api
    )
    {
        var implicitScenario = EdgeScenario();
        var first = new CappedXminNote(Id, "first");
        var second = new CappedXminNote(
            Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff"),
            "second"
        );

        implicitScenario.Database.ReturnsVersions(10u, HighXmin);

        await using (var session = implicitScenario.Factory.OpenSession())
        {
            session.Add(first);
            session.Add(second);

            await Assert
                .That(async () => await session.Flush(api))
                .Throws<ArgumentOutOfRangeException>();

            await Assert.That(implicitScenario.Database.Persisted).IsEmpty();
            await Assert.That(implicitScenario.Database.Events).Contains("rollback");
            await Assert.That(implicitScenario.Database.Events).DoesNotContain("commit");
            await Assert.That(first.Version).IsNull();
            await Assert.That(second.Version).IsNull();
            await Assert.That(session.State).IsEqualTo(SessionState.Open);

            session.Clear();
        }

        var txScenario = EdgeScenario();
        var inTx = new CappedXminNote(Id, "in-tx");

        txScenario.Database.ReturnsVersions(HighXmin);

        await using (var session = txScenario.Factory.OpenSession())
        await using (var transaction = await session.Begin(api))
        {
            session.Add(inTx);

            await Assert
                .That(async () => await session.Flush(api))
                .Throws<ArgumentOutOfRangeException>();

            await Assert.That(inTx.Version).IsNull();
            await Assert
                .That(async () => await transaction.Commit(api))
                .Throws<InvalidOperationException>();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task GeneratedVersionConverterFailureInAutocommitFaultsSessionWithClearError(
        SessionApi api
    )
    {
        var singleScenario = EdgeScenario();
        var single = new CappedXminNote(Id, "single");

        singleScenario.Database.ReturnsVersions(HighXmin);

        await using (var session = singleScenario.Factory.OpenSession())
        {
            session.Add(single);

            var error = await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>();

            await Assert.That(error!.InnerException).IsTypeOf<ArgumentOutOfRangeException>();
            await Assert.That(single.Version).IsNull();
            await Assert.That(session.State).IsEqualTo(SessionState.Faulted);

            await Assert.That(() => session.Clear()).ThrowsExactly<InvalidOperationException>();
            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>();
        }

        var batchScenario = EdgeScenario(WriteBatching.Atomic);
        var first = new CappedXminNote(Id, "first");
        var second = new CappedXminNote(
            Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff"),
            "second"
        );

        batchScenario.Database.ReturnsVersions(10u, HighXmin);

        await using (var session = batchScenario.Factory.OpenSession())
        {
            session.Add(first);
            session.Add(second);

            var error = await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>();

            await Assert.That(error!.InnerException).IsTypeOf<ArgumentOutOfRangeException>();
            await Assert.That(first.Version).IsNull();
            await Assert.That(second.Version).IsNull();
            await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
            await Assert.That(() => session.Clear()).ThrowsExactly<InvalidOperationException>();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NonDeterministicConverterFailureDuringAcceptFaultsSessionWithoutHalfState(
        SessionApi api
    )
    {
        var scenario = EdgeScenario();

        scenario.Database.ReturnsRow([("id", Id), ("body", "initial"), ("version", 1)]);

        await using var session = scenario.Factory.OpenSession();
        var note = (await session.Get<FlakyNote, Guid>(api, Id))!;

        note.Edit("edited");

        // Call 1 (pre-validation during BindUpdate) succeeds; call 2 (AdvanceVersion during accept) throws.
        FlakyRevisionConverter.ArmFailureOnCall(2);

        try
        {
            var error = await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>();

            await Assert.That(error!.InnerException).IsTypeOf<InvalidOperationException>();
            await Assert.That(error.InnerException!.Message).Contains("non-deterministic failure");
            await Assert.That(session.State).IsEqualTo(SessionState.Faulted);

            var clearError = await Assert
                .That(() => session.Clear())
                .ThrowsExactly<InvalidOperationException>();

            await Assert.That(clearError!.Message).Contains("must be discarded");
            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("must be discarded");
        }
        finally
        {
            FlakyRevisionConverter.Disarm();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LockedReadWithByteArrayStructVersionMatchesInProviderSpace(SessionApi api)
    {
        var scenario = EdgeScenario();

        scenario.Database.ReturnsRow([("id", Id), ("body", "initial"), ("version", 4)]);

        await using var session = scenario.Factory.OpenSession();
        var note = (await session.Get<ByteVersionNote, Guid>(api, Id))!;

        await Assert.That(BitConverter.ToInt32(note.Version.Bytes, 0)).IsEqualTo(4);

        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow([("id", Id), ("body", "initial"), ("version", 4)]);

        var matched = await List(
            session.Query<ByteVersionNote>().SetLockMode(LockMode.Upgrade),
            api
        );

        await Assert.That(matched).Count().IsEqualTo(1);
        await Assert.That(ReferenceEquals(matched[0], note)).IsTrue();
        await Assert.That(BitConverter.ToInt32(matched[0].Version.Bytes, 0)).IsEqualTo(4);

        scenario.Database.ReturnsRow([("id", Id), ("body", "changed"), ("version", 5)]);

        await Assert
            .That(async () =>
                await List(session.Query<ByteVersionNote>().SetLockMode(LockMode.Upgrade), api)
            )
            .Throws<StaleObjectStateException>();

        await transaction.Rollback(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LockModeUpgradeMatchesEqualAndRejectsStaleForConvertedXminAndCounter(
        SessionApi api
    )
    {
        var xminScenario = Scenario();

        xminScenario.Database.ReturnsRow([("id", Id), ("body", "initial"), ("xmin", HighXmin)]);

        await using (var session = xminScenario.Factory.OpenSession())
        {
            var note = (await session.Get<StampedNote, Guid>(api, Id))!;

            await using var transaction = await session.Begin(api);

            xminScenario.Database.ReturnsRow([("id", Id), ("body", "initial"), ("xmin", HighXmin)]);

            var matched = await List(
                session.Query<StampedNote>().SetLockMode(LockMode.Upgrade),
                api
            );

            await Assert.That(matched).Count().IsEqualTo(1);
            await Assert.That(ReferenceEquals(matched[0], note)).IsTrue();
            await Assert.That(matched[0].Version).IsEqualTo(new RowVersion(HighXmin));

            xminScenario.Database.ReturnsRow([
                ("id", Id),
                ("body", "changed"),
                ("xmin", HighXmin + 1),
            ]);

            await Assert
                .That(async () =>
                    await List(session.Query<StampedNote>().SetLockMode(LockMode.Upgrade), api)
                )
                .Throws<StaleObjectStateException>();

            await transaction.Rollback(api);
        }

        var counterScenario = Scenario();

        counterScenario.Database.ReturnsRow([("id", Id), ("body", "initial"), ("revision", 7L)]);

        await using (var session = counterScenario.Factory.OpenSession())
        {
            var note = (await session.Get<RevisionNote, Guid>(api, Id))!;

            await using var transaction = await session.Begin(api);

            counterScenario.Database.ReturnsRow([
                ("id", Id),
                ("body", "initial"),
                ("revision", 7L),
            ]);

            var matched = await List(
                session.Query<RevisionNote>().SetLockMode(LockMode.Upgrade),
                api
            );

            await Assert.That(matched).Count().IsEqualTo(1);
            await Assert.That(ReferenceEquals(matched[0], note)).IsTrue();
            await Assert.That(matched[0].Revision).IsEqualTo(new Revision(7));

            counterScenario.Database.ReturnsRow([
                ("id", Id),
                ("body", "changed"),
                ("revision", 8L),
            ]);

            await Assert
                .That(async () =>
                    await List(session.Query<RevisionNote>().SetLockMode(LockMode.Upgrade), api)
                )
                .Throws<StaleObjectStateException>();

            await transaction.Rollback(api);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ConverterThrowingStaleObjectStateInAutocommitFaultsSessionAndPreventsResend(
        SessionApi api
    )
    {
        var singleScenario = EdgeScenario();

        singleScenario.Database.ReturnsVersions(10u);

        await using (var session = singleScenario.Factory.OpenSession())
        {
            var note = new StaleXminNote(Id, "single");

            session.Add(note);

            var error = await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>();

            await Assert.That(error!.InnerException).IsTypeOf<StaleObjectStateException>();
            await Assert.That(note.Version).IsNull();
            await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
            await Assert.That(singleScenario.Database.Commands).Count().IsEqualTo(1);

            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("must be discarded");

            await Assert.That(singleScenario.Database.Commands).Count().IsEqualTo(1);
        }

        var batchScenario = EdgeScenario(WriteBatching.Atomic);

        batchScenario.Database.ReturnsVersions(10u, 11u);

        await using (var session = batchScenario.Factory.OpenSession())
        {
            var first = new StaleXminNote(Id, "first");
            var second = new StaleXminNote(
                Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff"),
                "second"
            );

            session.Add(first);
            session.Add(second);

            var error = await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>();

            await Assert.That(error!.InnerException).IsTypeOf<StaleObjectStateException>();
            await Assert.That(first.Version).IsNull();
            await Assert.That(second.Version).IsNull();
            await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
            await Assert.That(batchScenario.Database.Commands).Count().IsEqualTo(2);

            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("must be discarded");

            await Assert.That(batchScenario.Database.Commands).Count().IsEqualTo(2);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ConverterThrowingOutOfMemoryFaultsSessionWithoutWrapping(SessionApi api)
    {
        var singleScenario = EdgeScenario();

        singleScenario.Database.ReturnsVersions(10u);

        await using (var session = singleScenario.Factory.OpenSession())
        {
            session.Add(new OomXminNote(Id, "single"));

            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<OutOfMemoryException>();

            await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("must be discarded");
        }

        var batchScenario = EdgeScenario(WriteBatching.Atomic);

        batchScenario.Database.ReturnsVersions(10u, 11u);

        await using (var session = batchScenario.Factory.OpenSession())
        {
            session.Add(new OomXminNote(Id, "first"));
            session.Add(
                new OomXminNote(Guid.Parse("7f9619ff-8b86-d011-b42d-00c04fc964ff"), "second")
            );

            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<OutOfMemoryException>();

            await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
        }

        var acceptScenario = EdgeScenario();

        acceptScenario.Database.ReturnsRow([("id", Id), ("body", "initial"), ("version", 1)]);

        await using (var session = acceptScenario.Factory.OpenSession())
        {
            var note = (await session.Get<FlakyNote, Guid>(api, Id))!;

            note.Edit("edited");
            FlakyRevisionConverter.ArmOutOfMemoryOnCall(2);

            try
            {
                await Assert
                    .That(async () => await session.Flush(api))
                    .ThrowsExactly<OutOfMemoryException>();

                await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
                await Assert
                    .That(async () => await session.Flush(api))
                    .ThrowsExactly<InvalidOperationException>()
                    .WithMessageContaining("must be discarded");
            }
            finally
            {
                FlakyRevisionConverter.Disarm();
            }
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NonDeterministicConverterFailureDuringAcceptInUserTransactionMarksRollbackOnlyAndFaultsSession(
        SessionApi api
    )
    {
        var scenario = EdgeScenario();

        scenario.Database.ReturnsRow([("id", Id), ("body", "initial"), ("version", 1)]);

        await using var session = scenario.Factory.OpenSession();
        var note = (await session.Get<FlakyNote, Guid>(api, Id))!;

        await using var transaction = await session.Begin(api);

        note.Edit("edited");
        FlakyRevisionConverter.ArmFailureOnCall(2);

        try
        {
            var error = await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>();

            await Assert.That(error!.InnerException).IsTypeOf<InvalidOperationException>();
            await Assert.That(error.InnerException!.Message).Contains("non-deterministic failure");
            await Assert.That(error.Message).Contains("active transaction");
            await Assert.That(error.Message).Contains("rolled back");
            await Assert.That(error.Message).DoesNotContain("committed");
            await Assert.That(session.State).IsEqualTo(SessionState.Faulted);

            await Assert
                .That(async () => await transaction.Commit(api))
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("rollback-only");

            await Assert
                .That(() => session.Clear())
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("must be discarded");

            await Assert
                .That(async () => await session.Flush(api))
                .ThrowsExactly<InvalidOperationException>()
                .WithMessageContaining("must be discarded");
        }
        finally
        {
            FlakyRevisionConverter.Disarm();
        }
    }

    private static SessionScenario EdgeScenario(WriteBatching? batching = null) =>
        new(register: RegisterEdge, batching: batching);

    private static void RegisterEdge(MappingCatalog catalog)
    {
        catalog.Add<CappedNotePersistence, CappedNote, Guid, CappedNoteSnapshot>();
        catalog.Add<RejectSeedNotePersistence, RejectSeedNote, Guid, RejectSeedNoteSnapshot>();
        catalog.Add<CappedXminNotePersistence, CappedXminNote, Guid, CappedXminNoteSnapshot>();
        catalog.Add<FlakyNotePersistence, FlakyNote, Guid, FlakyNoteSnapshot>();
        catalog.Add<ByteVersionNotePersistence, ByteVersionNote, Guid, ByteVersionNoteSnapshot>();
        catalog.Add<StaleXminNotePersistence, StaleXminNote, Guid, StaleXminNoteSnapshot>();
        catalog.Add<OomXminNotePersistence, OomXminNote, Guid, OomXminNoteSnapshot>();
    }

    private static async ValueTask<IList<T>> List<T>(ICriteria<T> criteria, SessionApi api)
        where T : class => api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

    private static SessionScenario Scenario() => new(register: Register);

    private static void Register(MappingCatalog catalog)
    {
        SessionScenario.RegisterOrdersAndLabels(catalog);
        catalog.Add<StampedNotePersistence, StampedNote, Guid, StampedNoteSnapshot>();
        catalog.Add<RevisionNotePersistence, RevisionNote, Guid, RevisionNoteSnapshot>();
        catalog.Add<
            OptionalCounterNotePersistence,
            OptionalCounterNote,
            Guid,
            OptionalCounterNoteSnapshot
        >();
        catalog.Add<
            OptionalXminNotePersistence,
            OptionalXminNote,
            Guid,
            OptionalXminNoteSnapshot
        >();
    }
}
