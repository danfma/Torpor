using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.RowVersions;
using Torpor.Samples.Tests.RowVersions;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// Converted and nullable versions through the multiple calls of the stateless session over the fake
/// database (ADR-0033, Decision 4; ADR-0030, Decisions 3 to 5): the seed of every null counter of an
/// import and the update that follows it, and a converter that rejects the version one element of a
/// call returned, which must leave every instance as it was, because every returned version is
/// verified before any entity is changed.
/// </summary>
public sealed class StatelessConvertedVersionMultipleTests
{
    private const string UpdateRevisionNote =
        "UPDATE \"revision_notes\" SET \"body\" = $1, \"revision\" = $2 WHERE \"id\" = $3 AND \"revision\" = $4";

    [Test]
    [MatrixDataSource]
    public async Task InsertMultipleSeedsEveryNullCounterAndTheUpdateMultipleThatFollowsIsNotStale(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(true, false)] bool sameSession,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var scenario = Scenario(batching);
        var notes = Enumerable
            .Range(1, 3)
            .Select(index => new RevisionNote(Guid.NewGuid(), $"draft {index}"))
            .ToList();

        await using var inserting = scenario.Factory.OpenStatelessSession();

        await inserting.InsertMultiple(api, notes);

        await Assert.That(RevisionsOf(notes)).IsEqualTo("1,1,1");

        foreach (var note in notes)
        {
            note.Edit($"{note.Body} edited");
        }

        var before = scenario.Database.Commands.Count;

        await using var other = sameSession ? null : scenario.Factory.OpenStatelessSession();

        await (other ?? inserting).UpdateMultiple(api, notes);

        // Every update checks the seed the insert gave, and sets the next counter: none is stale.
        var updates = scenario.Database.Commands.Skip(before).ToList();

        await Assert.That(updates).Count().IsEqualTo(3);
        await Assert.That(updates.All(update => update.Sql == UpdateRevisionNote)).IsTrue();
        await Assert
            .That(string.Join("\n", updates.Select(update => update.ParameterText)))
            .IsEqualTo(
                string.Join(
                    "\n",
                    notes.Select(note => $"String:{note.Body} | Int64:2 | Guid:{note.Id} | Int64:1")
                )
            );
        await Assert.That(RevisionsOf(notes)).IsEqualTo("2,2,2");
    }

    [Test]
    [MatrixDataSource]
    public async Task AReturnedVersionTheConverterRejectsInTheMiddleUndoesTheCallAndChangesNoInstance(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var scenario = EdgeScenario(batching);
        var notes = Enumerable
            .Range(1, 3)
            .Select(index => new CappedXminNote(Guid.NewGuid(), $"xmin {index}"))
            .ToList();

        scenario.Database.ReturnsVersions(100, 4_000_000_000, 102);

        await using var session = scenario.Factory.OpenStatelessSession();

        // Outside a transaction the call began its own, which the failure rolled back: the version
        // of the first element, verified before the failing one, was not kept either.
        await Assert
            .That(async () => await session.InsertMultiple(api, notes))
            .ThrowsExactly<ArgumentOutOfRangeException>();

        await Assert.That(notes.All(note => note.Version is null)).IsTrue();
        await Assert.That(scenario.Database.Events).Contains("rollback");
        await Assert.That(scenario.Database.Events).DoesNotContain("commit");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task AReturnedVersionTheConverterRejectsInTheMiddleOfAnAtomicBatchChangesNoInstance(
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var scenario = EdgeScenario(WriteBatching.Atomic);
        var notes = Enumerable
            .Range(1, 3)
            .Select(index => new CappedXminNote(Guid.NewGuid(), $"xmin {index}"))
            .ToList();

        scenario.Database.ReturnsVersions(100, 4_000_000_000, 102);

        await using var session = scenario.Factory.OpenStatelessSession();

        // The batch applied on its own and nothing can undo it, so the session says so; no instance
        // keeps a version, as none was accepted.
        await Assert
            .That(async () => await session.InsertMultiple(api, notes))
            .ThrowsExactly<InvalidOperationException>();

        await Assert.That(notes.All(note => note.Version is null)).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    [MatrixDataSource]
    public async Task AReturnedVersionTheConverterRejectsInTheMiddleInsideATransactionChangesNoInstance(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var scenario = EdgeScenario(batching);
        var notes = Enumerable
            .Range(1, 3)
            .Select(index => new CappedXminNote(Guid.NewGuid(), $"xmin {index}"))
            .ToList();

        scenario.Database.ReturnsVersions(100, 4_000_000_000, 102);

        await using var session = scenario.Factory.OpenStatelessSession();
        await using var transaction = await session.Begin(api);

        await Assert
            .That(async () => await session.InsertMultiple(api, notes))
            .ThrowsExactly<ArgumentOutOfRangeException>();

        await Assert.That(notes.All(note => note.Version is null)).IsTrue();
        await Assert
            .That(async () => await transaction.Commit(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("rollback-only");
    }

    private static string RevisionsOf(IEnumerable<RevisionNote> notes) =>
        string.Join(",", notes.Select(note => note.Revision?.Value));

    private static SessionScenario Scenario(WriteBatching batching) =>
        new(register: Register, batching: Batching(batching));

    private static void Register(MappingCatalog catalog) =>
        catalog.Add<RevisionNotePersistence, RevisionNote, Guid, RevisionNoteSnapshot>();

    private static SessionScenario EdgeScenario(WriteBatching batching) =>
        new(register: RegisterEdge, batching: Batching(batching));

    private static void RegisterEdge(MappingCatalog catalog) =>
        catalog.Add<CappedXminNotePersistence, CappedXminNote, Guid, CappedXminNoteSnapshot>();

    private static WriteBatching? Batching(WriteBatching batching) =>
        batching == WriteBatching.None ? null : batching;
}
