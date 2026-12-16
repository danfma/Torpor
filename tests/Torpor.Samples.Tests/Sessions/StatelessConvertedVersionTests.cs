using System;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.RowVersions;
using Torpor.Sessions;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// Converted and nullable versions through the stateless session over the fake database (ADR-0033,
/// Decision 4; ADR-0030, Decisions 3 to 5): the seed of a null counter, the generated version
/// returned by a statement, and what a converter that throws leaves, before the send and after it.
/// </summary>
public sealed class StatelessConvertedVersionTests
{
    private const uint Xmin = 100;

    private const string InsertRevisionNote =
        "INSERT INTO \"revision_notes\" (\"id\", \"body\", \"revision\") VALUES ($1, $2, $3)";

    private const string UpdateRevisionNote =
        "UPDATE \"revision_notes\" SET \"body\" = $1, \"revision\" = $2 WHERE \"id\" = $3 AND \"revision\" = $4";

    private const string UpdateStampedNote =
        "UPDATE \"stamped_notes\" SET \"body\" = $1 WHERE \"id\" = $2 AND \"xmin\" = $3 RETURNING \"xmin\"";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullCounterIsSeededByTheInsertAndTheNextUpdateOfTheSameSessionIsNotStale(
        SessionApi api
    )
    {
        var scenario = Scenario();
        var note = new RevisionNote(Id, "draft");

        await using var session = scenario.Factory.OpenStatelessSession();

        await session.Insert(api, note);

        await Assert
            .That(scenario.Database.Commands[0].ParameterText)
            .IsEqualTo($"Guid:{Id} | String:draft | Int64:1");
        await Assert.That(note.Revision).IsEqualTo(new Revision(1));

        note.Edit("edited");
        await session.Update(api, note);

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
    public async Task ANullCounterSeededByOneSessionIsNotStaleInAnotherAndAnExplicitSeedIsKept(
        SessionApi api
    )
    {
        var scenario = Scenario();
        var note = new RevisionNote(Id, "draft");
        var preset = new RevisionNote(Guid.NewGuid(), "preset", new Revision(5));

        await using (var inserting = scenario.Factory.OpenStatelessSession())
        {
            await inserting.Insert(api, note);
            await inserting.Insert(api, preset);
        }

        await Assert.That(preset.Revision).IsEqualTo(new Revision(5));

        note.Edit("edited");

        await using (var updating = scenario.Factory.OpenStatelessSession())
        {
            await updating.Update(api, note);
        }

        await Assert
            .That(scenario.Database.Commands[^1].ParameterText)
            .IsEqualTo($"String:edited | Int64:2 | Guid:{Id} | Int64:1");
        await Assert.That(note.Revision).IsEqualTo(new Revision(2));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullCounterThatWasNeverInsertedIsStaleLikeTheStatefulSessionsOne(
        SessionApi api
    )
    {
        var scenario = Scenario();
        var note = new RevisionNote(Id, "never inserted");

        scenario.Database.AffectsRows(0);

        await using var session = scenario.Factory.OpenStatelessSession();

        await Assert
            .That(async () => await session.Update(api, note))
            .Throws<StaleObjectStateException>();
        await Assert.That(note.Revision).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullableConvertedXminIsKeptFromTheInsertAndCheckedByTheUpdate(SessionApi api)
    {
        var scenario = Scenario();
        var note = new StampedNote(Id, "draft");

        scenario.Database.ReturnsVersions(Xmin, Xmin + 1);

        await using var session = scenario.Factory.OpenStatelessSession();

        await session.Insert(api, note);

        await Assert.That(note.Version).IsEqualTo(new RowVersion(Xmin));

        note.Edit("edited");
        await session.Update(api, note);

        var update = scenario.Database.Commands[1];

        await Assert.That(update.Sql).IsEqualTo(UpdateStampedNote);
        await Assert
            .That(update.ParameterText)
            .IsEqualTo($"String:edited | Guid:{Id} | Int32:{Xmin}");
        await Assert.That(note.Version).IsEqualTo(new RowVersion(Xmin + 1));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANullableUnconvertedXminIsKeptFromTheInsertAndTheUpdate(SessionApi api)
    {
        var scenario = Scenario();
        var note = new OptionalXminNote(Id, "draft");

        scenario.Database.ReturnsVersions(Xmin, Xmin + 1);

        await using var session = scenario.Factory.OpenStatelessSession();

        await session.Insert(api, note);

        await Assert.That(note.RowVersion).IsEqualTo(Xmin);

        note.Edit("edited");
        await session.Update(api, note);

        await Assert.That(note.RowVersion).IsEqualTo(Xmin + 1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASeedTheConverterRejectsSendsNothingAndLeavesTheSessionOpen(SessionApi api)
    {
        var scenario = EdgeScenario();
        var note = new RejectSeedNote(Id, "seed");

        await using var session = scenario.Factory.OpenStatelessSession();

        await Assert
            .That(async () => await session.Insert(api, note))
            .ThrowsExactly<ArgumentOutOfRangeException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(note.Version).IsNull();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ANextCounterTheConverterRejectsSendsNothingAndLeavesTheTransactionCommittable(
        SessionApi api
    )
    {
        var scenario = EdgeScenario();
        var note = new CappedNote(Id, "capped", new CappedRevision(2));

        await using var session = scenario.Factory.OpenStatelessSession();
        await using var transaction = await session.Begin(api);

        await Assert
            .That(async () => await session.Update(api, note))
            .ThrowsExactly<ArgumentOutOfRangeException>();

        await Assert.That(scenario.Database.Commands).IsEmpty();
        await Assert.That(note.Version).IsEqualTo(new CappedRevision(2));
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        await transaction.Commit(api);

        await Assert.That(scenario.Database.Events).Contains("commit");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReturnedXminTheConverterRejectsFaultsTheSessionInAutocommit(SessionApi api)
    {
        var scenario = EdgeScenario();
        var note = new CappedXminNote(Id, "xmin");

        scenario.Database.ReturnsVersions(4_000_000_000);

        await using var session = scenario.Factory.OpenStatelessSession();

        var failure = await Assert
            .That(async () => await session.Insert(api, note))
            .ThrowsExactly<InvalidOperationException>();

        await Assert.That(failure!.InnerException).IsTypeOf<ArgumentOutOfRangeException>();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
        await Assert.That(note.Version).IsNull();
        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AReturnedXminTheConverterRejectsInATransactionFailsAfterTheSend(
        SessionApi api
    )
    {
        var scenario = EdgeScenario();
        var note = new CappedXminNote(Id, "xmin");

        scenario.Database.ReturnsVersions(4_000_000_000);

        await using var session = scenario.Factory.OpenStatelessSession();
        await using var transaction = await session.Begin(api);

        await Assert
            .That(async () => await session.Insert(api, note))
            .ThrowsExactly<ArgumentOutOfRangeException>();

        await Assert.That(note.Version).IsNull();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");
    }

    [Test]
    [Arguments(SessionApi.Sync, false)]
    [Arguments(SessionApi.Async, false)]
    [Arguments(SessionApi.Sync, true)]
    [Arguments(SessionApi.Async, true)]
    public async Task AnAcceptanceThatThrowsIsWrappedAndSaysWhereTheWriteIs(
        SessionApi api,
        bool inTransaction
    )
    {
        var scenario = EdgeScenario();
        var note = new FlakyNote(Id, "flaky", new FlakyRevision(1));

        await using var session = scenario.Factory.OpenStatelessSession();

        // The first converter call validates the next counter before the send; the second accepts it.
        FlakyRevisionConverter.ArmFailureOnCall(2);

        try
        {
            if (inTransaction)
            {
                await using var transaction = await session.Begin(api);

                await Assert
                    .That(async () => await session.Update(api, note))
                    .ThrowsExactly<InvalidOperationException>()
                    .WithMessageContaining("inside the active transaction");
                await Assert
                    .That(async () => await transaction.Commit(api))
                    .Throws<InvalidOperationException>()
                    .WithMessageContaining("rollback-only");
            }
            else
            {
                var failure = await Assert
                    .That(async () => await session.Update(api, note))
                    .ThrowsExactly<InvalidOperationException>()
                    .WithMessageContaining("committed");

                await Assert.That(failure!.InnerException!.Message).Contains("non-deterministic");
                await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
            }
        }
        finally
        {
            FlakyRevisionConverter.Disarm();
        }

        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    private static SessionScenario Scenario() => new(register: Register);

    private static void Register(MappingCatalog catalog)
    {
        catalog.Add<StampedNotePersistence, StampedNote, Guid, StampedNoteSnapshot>();
        catalog.Add<RevisionNotePersistence, RevisionNote, Guid, RevisionNoteSnapshot>();
        catalog.Add<
            OptionalXminNotePersistence,
            OptionalXminNote,
            Guid,
            OptionalXminNoteSnapshot
        >();
    }

    private static SessionScenario EdgeScenario() => new(register: RegisterEdge);

    private static void RegisterEdge(MappingCatalog catalog)
    {
        catalog.Add<CappedNotePersistence, CappedNote, Guid, CappedNoteSnapshot>();
        catalog.Add<RejectSeedNotePersistence, RejectSeedNote, Guid, RejectSeedNoteSnapshot>();
        catalog.Add<CappedXminNotePersistence, CappedXminNote, Guid, CappedXminNoteSnapshot>();
        catalog.Add<FlakyNotePersistence, FlakyNote, Guid, FlakyNoteSnapshot>();
    }
}
