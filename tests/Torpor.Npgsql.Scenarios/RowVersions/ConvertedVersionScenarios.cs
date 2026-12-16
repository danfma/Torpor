using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.MultiTenancy;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.RowVersions;

/// <summary>
/// A DTO projecting <c>xmin</c> into a converted <see cref="RowVersion"/>? (ADR-0030, Decision 7).
/// </summary>
public sealed record StampedNoteSummary(Guid Id, string Body, RowVersion? Version);

/// <summary>
/// Converted and nullable <c>Version&lt;T&gt;</c> declarations (ADR-0030, Decisions 3 to 7)
/// against a real PostgreSQL: value-object <c>xmin</c> and counter versions, initial seed,
/// accepted-only population, stale writes, <c>LockMode.Force</c>, <c>EntityRefresh</c>, native SQL,
/// criteria, and schema validation. A suite inherits them with <c>[InheritsTests]</c> so they run
/// under JIT and Native AOT.
/// </summary>
public abstract class ConvertedVersionScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE TABLE IF NOT EXISTS stamped_notes (
            id uuid PRIMARY KEY, body text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS revision_notes (
            id uuid PRIMARY KEY, body text NOT NULL, revision bigint NOT NULL
        );
        CREATE TABLE IF NOT EXISTS optional_counter_notes (
            id uuid PRIMARY KEY, body text NOT NULL, version integer NOT NULL
        );
        CREATE TABLE IF NOT EXISTS optional_xmin_notes (
            id uuid PRIMARY KEY, body text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS fixed_revision_notes (
            id uuid PRIMARY KEY, body text NOT NULL, revision bigint NOT NULL
        );
        CREATE TABLE IF NOT EXISTS versioned_shelves (
            id uuid PRIMARY KEY, name text NOT NULL, version bigint NOT NULL
        );
        CREATE TABLE IF NOT EXISTS versioned_shelf_items (
            id uuid PRIMARY KEY, label text NOT NULL,
            shelf_id uuid NOT NULL REFERENCES versioned_shelves (id)
        );
        CREATE TABLE IF NOT EXISTS stamped_shelves (
            id uuid PRIMARY KEY, name text NOT NULL
        );
        CREATE TABLE IF NOT EXISTS stamped_shelf_items (
            id uuid PRIMARY KEY, label text NOT NULL,
            shelf_id uuid NOT NULL REFERENCES stamped_shelves (id)
        );
        """;

    private static readonly ResultTransformer<StampedNoteSummary> SummaryTransformer =
        Transformers.AliasToBean<StampedNoteSummary>();

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task StampedNoteInsertFillsConvertedXminAndFailedInsertLeavesNull(SessionApi api)
    {
        var id = Guid.NewGuid();
        var note = new StampedNote(id, "first");

        await using (var session = Factory().OpenSession())
        {
            session.Add(note);
            await Assert.That(note.Version).IsNull();

            await session.Flush(api);

            await Assert.That(note.Version).IsNotNull();
            await Assert
                .That(note.Version!.Value)
                .IsEqualTo(new RowVersion(await XminAsync("stamped_notes", id)));
        }

        // Duplicate PK failure leaves the new entity's version null.
        var duplicate = new StampedNote(id, "duplicate");

        await using (var failing = Factory().OpenSession())
        {
            failing.Add(duplicate);

            await Assert.That(async () => await failing.Flush(api)).Throws<PostgresException>();

            await Assert.That(duplicate.Version).IsNull();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task StampedNoteUpdatesChecksAndDeletesThroughConvertedXmin(SessionApi api)
    {
        var id = Guid.NewGuid();
        RowVersion initial;

        await using (var setup = Factory().OpenSession())
        {
            var note = new StampedNote(id, "one");

            setup.Add(note);
            await setup.Flush(api);
            initial = note.Version!.Value;
        }

        await using (var session = Factory().OpenSession())
        {
            var loaded = (await session.Get<StampedNote, Guid>(api, id))!;

            await Assert.That(loaded.Version).IsEqualTo(initial);

            loaded.Edit("two");
            await session.Flush(api);

            await Assert.That(loaded.Version).IsNotNull();
            await Assert.That(loaded.Version!.Value).IsNotEqualTo(initial);
            await Assert
                .That(loaded.Version!.Value)
                .IsEqualTo(new RowVersion(await XminAsync("stamped_notes", id)));
        }

        await using (var deleting = Factory().OpenSession())
        {
            var loaded = (await deleting.Get<StampedNote, Guid>(api, id))!;

            deleting.Delete(loaded);
            await deleting.Flush(api);

            await Assert.That(await CountAsync("stamped_notes", id)).IsEqualTo(0L);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task StampedNoteRefusesStaleUpdateAndStaleDelete(SessionApi api)
    {
        var id = await SeedStampedAsync("loaded");

        await using var first = Factory().OpenSession();
        await using var second = Factory().OpenSession();

        var winner = (await first.Get<StampedNote, Guid>(api, id))!;
        var loser = (await second.Get<StampedNote, Guid>(api, id))!;

        winner.Edit("winner");
        await first.Flush(api);

        loser.Edit("loser");

        await Assert
            .That(async () => await second.Flush(api))
            .Throws<StaleObjectStateException>()
            .WithMessageContaining(nameof(StampedNote));

        await ExecuteAsync("UPDATE stamped_notes SET body = body WHERE id = $1", id);

        await using var deleter = Factory().OpenSession();
        var stale = (await deleter.Get<StampedNote, Guid>(api, id))!;

        await ExecuteAsync("UPDATE stamped_notes SET body = 'external' WHERE id = $1", id);
        deleter.Delete(stale);

        await Assert.That(async () => await deleter.Flush(api)).Throws<StaleObjectStateException>();

        await Assert.That(await BodyAsync("stamped_notes", id)).IsEqualTo("external");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task StampedNoteSupportsLockForceUpgradeRefreshAndNativeSql(SessionApi api)
    {
        // Native SQL: INSERT ... RETURNING xmin read as RowVersion?, WHERE xmin = {version},
        // RowVersion? null hole, and AliasToBean DTO projection with RowVersion?.
        var nativeId = Guid.NewGuid();
        RowVersion? insertedVersion;

        await using (var nativeSession = Factory().OpenSession())
        {
            insertedVersion = await nativeSession
                .CreateSQLQuery(
                    $"INSERT INTO stamped_notes (id, body) VALUES ({nativeId}, {"native"}) RETURNING xmin"
                )
                .UniqueResult<RowVersion?>(api);

            await Assert.That(insertedVersion).IsNotNull();
            await Assert
                .That(insertedVersion!.Value)
                .IsEqualTo(new RowVersion(await XminAsync("stamped_notes", nativeId)));

            var versionValue = insertedVersion.Value;
            var body = await nativeSession
                .CreateSQLQuery(
                    $"SELECT body FROM stamped_notes WHERE id = {nativeId} AND xmin = {versionValue}"
                )
                .UniqueResult<string>(api);

            await Assert.That(body).IsEqualTo("native");

            RowVersion? nullVersion = null;
            var matchedNull = await nativeSession
                .CreateSQLQuery(
                    $"SELECT count(*) FROM stamped_notes WHERE id = {nativeId} AND ({nullVersion} IS NULL)"
                )
                .UniqueResult<long>(api);

            await Assert.That(matchedNull).IsEqualTo(1L);

            var dtos = await nativeSession
                .CreateSQLQuery(
                    $"SELECT id, body, xmin AS version FROM stamped_notes WHERE id = {nativeId} UNION ALL SELECT {nativeId}, {"ghost"}, NULL::xid"
                )
                .SetResultTransformer(SummaryTransformer)
                .List(api);

            await Assert.That(dtos).Count().IsEqualTo(2);
            await Assert.That(dtos[0].Version).IsEqualTo(insertedVersion);
            await Assert.That(dtos[1].Body).IsEqualTo("ghost");
            await Assert.That(dtos[1].Version).IsNull();
        }

        // LockMode.Force advances xmin; another session holding the old version fails Upgrade.
        await using (var locker = Factory().OpenSession())
        await using (var behind = Factory().OpenSession())
        {
            var stale = (await behind.Get<StampedNote, Guid>(api, nativeId))!;
            var note = (await locker.Get<StampedNote, Guid>(api, nativeId))!;
            var before = note.Version!.Value;

            await using (var transaction = await locker.Begin(api))
            {
                await locker.Lock(api, note, LockMode.Force);
                await Assert.That(note.Version!.Value).IsNotEqualTo(before);

                await transaction.Commit(api);
            }

            await Assert
                .That(note.Version!.Value)
                .IsEqualTo(new RowVersion(await XminAsync("stamped_notes", nativeId)));

            await using var behindTx = await behind.Begin(api);

            await Assert
                .That(async () => await behind.Lock(api, stale, LockMode.Upgrade))
                .Throws<StaleObjectStateException>();

            await behindTx.Rollback(api);
        }

        // EntityRefresh.Version keeps pending body and updates Version; Full overwrites both.
        await using (var refresher = Factory().OpenSession())
        {
            refresher.FlushMode = FlushMode.Manual;

            var note = (await refresher.Get<StampedNote, Guid>(api, nativeId))!;

            note.Edit("pending-local");
            await ExecuteAsync(
                "UPDATE stamped_notes SET body = 'external-1' WHERE id = $1",
                nativeId
            );

            await refresher
                .CreateSQLQuery($"SELECT id, body, xmin FROM stamped_notes WHERE id = {nativeId}")
                .AddEntity<StampedNote>(EntityRefresh.Version)
                .UniqueResult(api);

            await Assert.That(note.Body).IsEqualTo("pending-local");
            await Assert
                .That(note.Version!.Value)
                .IsEqualTo(new RowVersion(await XminAsync("stamped_notes", nativeId)));

            await refresher.Flush(api);
            await Assert
                .That(await BodyAsync("stamped_notes", nativeId))
                .IsEqualTo("pending-local");

            await ExecuteAsync(
                "UPDATE stamped_notes SET body = 'external-2' WHERE id = $1",
                nativeId
            );

            await refresher
                .CreateSQLQuery($"SELECT id, body, xmin FROM stamped_notes WHERE id = {nativeId}")
                .AddEntity<StampedNote>(EntityRefresh.Full)
                .UniqueResult(api);

            await Assert.That(note.Body).IsEqualTo("external-2");
            await Assert
                .That(note.Version!.Value)
                .IsEqualTo(new RowVersion(await XminAsync("stamped_notes", nativeId)));
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RevisionNoteSeedsPreservesExplicitHandlesNullsForceRefreshAndCriteria(
        SessionApi api
    )
    {
        var id = Guid.NewGuid();
        var presetId = Guid.NewGuid();

        await using (var session = Factory().OpenSession())
        {
            var note = new RevisionNote(id, "seeded");
            var preset = new RevisionNote(presetId, "preset", new Revision(5));

            session.Add(note);
            session.Add(preset);
            await Assert.That(note.Revision).IsNull();

            await session.Flush(api);

            await Assert.That(note.Revision).IsEqualTo(new Revision(1));
            await Assert.That(preset.Revision).IsEqualTo(new Revision(5));
            await Assert.That(await RevisionAsync(id)).IsEqualTo(1L);
            await Assert.That(await RevisionAsync(presetId)).IsEqualTo(5L);

            note.Edit("second");
            await session.Flush(api);

            await Assert.That(note.Revision).IsEqualTo(new Revision(2));
            await Assert.That(await RevisionAsync(id)).IsEqualTo(2L);
        }

        // Failed insert (duplicate PK) leaves Revision null.
        var duplicate = new RevisionNote(id, "dup");

        await using (var failing = Factory().OpenSession())
        {
            failing.Add(duplicate);

            await Assert.That(async () => await failing.Flush(api)).Throws<PostgresException>();

            await Assert.That(duplicate.Revision).IsNull();
        }

        // Criteria over converted counter version + LockMode.Force + stale rejection + unseen null delete.
        await using (var session = Factory().OpenSession())
        {
            var matched = await List(
                session
                    .Query<RevisionNote>()
                    .Where(RevisionNoteColumns.Id.Eq(id))
                    .Where(RevisionNoteColumns.Revision.Eq(new Revision(2))),
                api
            );

            await Assert.That(matched).Count().IsEqualTo(1);
            await Assert.That(matched[0].Revision).IsEqualTo(new Revision(2));

            await using (var transaction = await session.Begin(api))
            {
                await session.Lock(api, matched[0], LockMode.Force);
                await Assert.That(matched[0].Revision).IsEqualTo(new Revision(3));

                await transaction.Commit(api);
            }

            await Assert.That(await RevisionAsync(id)).IsEqualTo(3L);
        }

        await using (var staleSession = Factory().OpenSession())
        {
            var stale = (await staleSession.Get<RevisionNote, Guid>(api, id))!;

            await ExecuteAsync(
                "UPDATE revision_notes SET body = 'external', revision = 10 WHERE id = $1",
                id
            );

            stale.Edit("lost");

            await Assert
                .That(async () => await staleSession.Flush(api))
                .Throws<StaleObjectStateException>();
        }

        // EntityRefresh.Version and EntityRefresh.Full read converted Revision?.
        await using (var refresher = Factory().OpenSession())
        {
            refresher.FlushMode = FlushMode.Manual;

            var loaded = (await refresher.Get<RevisionNote, Guid>(api, id))!;

            await Assert.That(loaded.Revision).IsEqualTo(new Revision(10));

            loaded.Edit("pending-edit");
            await ExecuteAsync(
                "UPDATE revision_notes SET body = 'external-rev', revision = 15 WHERE id = $1",
                id
            );

            await refresher
                .CreateSQLQuery($"SELECT id, body, revision FROM revision_notes WHERE id = {id}")
                .AddEntity<RevisionNote>(EntityRefresh.Version)
                .UniqueResult(api);

            await Assert.That(loaded.Revision).IsEqualTo(new Revision(15));
            await Assert.That(loaded.Body).IsEqualTo("pending-edit");

            await refresher.Flush(api);
            await Assert.That(loaded.Revision).IsEqualTo(new Revision(16));

            await ExecuteAsync(
                "UPDATE revision_notes SET body = 'reset-rev', revision = 20 WHERE id = $1",
                id
            );

            await refresher
                .CreateSQLQuery($"SELECT id, body, revision FROM revision_notes WHERE id = {id}")
                .AddEntity<RevisionNote>(EntityRefresh.Full)
                .UniqueResult(api);

            await Assert.That(loaded.Revision).IsEqualTo(new Revision(20));
            await Assert.That(loaded.Body).IsEqualTo("reset-rev");
        }

        // Unseen delete with null Revision binds NULL::bigint -> StaleObjectStateException.
        await using (var nullDeleter = Factory().OpenSession())
        {
            nullDeleter.Delete(new RevisionNote(id, "null-version", revision: null));

            await Assert
                .That(async () => await nullDeleter.Flush(api))
                .Throws<StaleObjectStateException>();
        }
    }

    [Test]
    public async Task NullableCounterVersionSchemaValidationRequiresNotNullColumn()
    {
        await using (var validSchema = await SchemaAsync(Ddl))
        {
            await Factory(validSchema.Provider).ValidateSchemaAsync();
        }

        const string nullableDdl = """
            CREATE TABLE stamped_notes (id uuid PRIMARY KEY, body text NOT NULL);
            CREATE TABLE revision_notes (id uuid PRIMARY KEY, body text NOT NULL, revision bigint NULL);
            CREATE TABLE optional_counter_notes (id uuid PRIMARY KEY, body text NOT NULL, version integer NOT NULL);
            CREATE TABLE optional_xmin_notes (id uuid PRIMARY KEY, body text NOT NULL);
            CREATE TABLE fixed_revision_notes (id uuid PRIMARY KEY, body text NOT NULL, revision bigint NOT NULL);
            CREATE TABLE versioned_shelves (id uuid PRIMARY KEY, name text NOT NULL, version bigint NOT NULL);
            CREATE TABLE versioned_shelf_items (
                id uuid PRIMARY KEY, label text NOT NULL,
                shelf_id uuid NOT NULL REFERENCES versioned_shelves (id)
            );
            CREATE TABLE stamped_shelves (id uuid PRIMARY KEY, name text NOT NULL);
            CREATE TABLE stamped_shelf_items (
                id uuid PRIMARY KEY, label text NOT NULL,
                shelf_id uuid NOT NULL REFERENCES stamped_shelves (id)
            );
            """;

        await using var invalidSchema = await SchemaAsync(nullableDdl);

        var exception = await Assert
            .That(() => Factory(invalidSchema.Provider).ValidateSchemaAsync())
            .Throws<SchemaValidationException>();

        var mismatch = exception!.Mismatches.Single();

        await Assert.That(mismatch.Kind).IsEqualTo(SchemaMismatchKind.ColumnAllowsNull);
        await Assert.That(mismatch.Table).IsEqualTo(TableName.From("revision_notes"));
        await Assert.That(mismatch.Column).IsEqualTo("revision");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UnconvertedNullableCounterAndXminRoundTripAndRejectStaleWrites(SessionApi api)
    {
        var counterId = Guid.NewGuid();
        var counter = new OptionalCounterNote(counterId, "one");

        await using (var session = Factory().OpenSession())
        {
            session.Add(counter);
            await Assert.That(counter.Version).IsNull();

            await session.Flush(api);
            await Assert.That(counter.Version).IsEqualTo(1);

            counter.Edit("two");
            await session.Flush(api);
            await Assert.That(counter.Version).IsEqualTo(2);
        }

        await ExecuteAsync(
            "UPDATE optional_counter_notes SET version = 9 WHERE id = $1",
            counterId
        );

        await using (var staleCounter = Factory().OpenSession())
        {
            var loaded = (await staleCounter.Get<OptionalCounterNote, Guid>(api, counterId))!;

            await ExecuteAsync(
                "UPDATE optional_counter_notes SET version = 10 WHERE id = $1",
                counterId
            );
            loaded.Edit("conflict");

            await Assert
                .That(async () => await staleCounter.Flush(api))
                .Throws<StaleObjectStateException>();
        }

        var xminId = Guid.NewGuid();
        var xminNote = new OptionalXminNote(xminId, "one");

        await using (var session = Factory().OpenSession())
        {
            session.Add(xminNote);
            await Assert.That(xminNote.RowVersion).IsNull();

            await session.Flush(api);
            await Assert.That(xminNote.RowVersion).IsNotNull();
            await Assert
                .That(xminNote.RowVersion!.Value)
                .IsEqualTo(await XminAsync("optional_xmin_notes", xminId));

            var inserted = xminNote.RowVersion!.Value;

            xminNote.Edit("two");
            await session.Flush(api);

            await Assert.That(xminNote.RowVersion!.Value).IsNotEqualTo(inserted);
            await Assert
                .That(xminNote.RowVersion!.Value)
                .IsEqualTo(await XminAsync("optional_xmin_notes", xminId));
        }

        await using (var staleXmin = Factory().OpenSession())
        {
            var loaded = (await staleXmin.Get<OptionalXminNote, Guid>(api, xminId))!;

            await ExecuteAsync("UPDATE optional_xmin_notes SET body = body WHERE id = $1", xminId);
            loaded.Edit("conflict");

            await Assert
                .That(async () => await staleXmin.Flush(api))
                .Throws<StaleObjectStateException>();
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task FixedRevisionNoteInsertsUpdatesLocksAndRejectsStale(SessionApi api)
    {
        var id = Guid.NewGuid();
        var note = new FixedRevisionNote(id, "first");

        await using (var session = Factory().OpenSession())
        {
            session.Add(note);
            await session.Flush(api);

            await Assert.That(note.Revision).IsEqualTo(new Revision(0));
            await Assert.That(await FixedRevisionAsync(id)).IsEqualTo(0L);

            note.Edit("second");
            await session.Flush(api);

            await Assert.That(note.Revision).IsEqualTo(new Revision(1));
            await Assert.That(await FixedRevisionAsync(id)).IsEqualTo(1L);
        }

        await using (var lockedSession = Factory().OpenSession())
        {
            var loaded = (await lockedSession.Get<FixedRevisionNote, Guid>(api, id))!;

            await using var transaction = await lockedSession.Begin(api);

            var matched = await List(
                lockedSession
                    .Query<FixedRevisionNote>()
                    .Where(FixedRevisionNoteColumns.Id.Eq(id))
                    .SetLockMode(LockMode.Upgrade),
                api
            );

            await Assert.That(matched).Contains(loaded);

            await lockedSession.Lock(api, loaded, LockMode.Force);
            await Assert.That(loaded.Revision).IsEqualTo(new Revision(2));

            await transaction.Commit(api);
        }

        await Assert.That(await FixedRevisionAsync(id)).IsEqualTo(2L);

        await using (var staleLockSession = Factory().OpenSession())
        {
            _ = (await staleLockSession.Get<FixedRevisionNote, Guid>(api, id))!;

            await ExecuteAsync("UPDATE fixed_revision_notes SET revision = 5 WHERE id = $1", id);

            await using var transaction = await staleLockSession.Begin(api);

            await Assert
                .That(async () =>
                    await List(
                        staleLockSession
                            .Query<FixedRevisionNote>()
                            .Where(FixedRevisionNoteColumns.Id.Eq(id))
                            .SetLockMode(LockMode.Upgrade),
                        api
                    )
                )
                .Throws<StaleObjectStateException>();
        }

        await using (var staleFlushSession = Factory().OpenSession())
        {
            var stale = (await staleFlushSession.Get<FixedRevisionNote, Guid>(api, id))!;

            await ExecuteAsync("UPDATE fixed_revision_notes SET revision = 6 WHERE id = $1", id);

            stale.Edit("lost");

            await Assert
                .That(async () => await staleFlushSession.Flush(api))
                .Throws<StaleObjectStateException>();
        }

        await using (var deleting = Factory().OpenSession())
        {
            var loaded = (await deleting.Get<FixedRevisionNote, Guid>(api, id))!;

            deleting.Delete(loaded);
            await deleting.Flush(api);

            await Assert.That(await CountAsync("fixed_revision_notes", id)).IsEqualTo(0L);
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task OwnerCollectionChangeSendsVersionOnlyUpdateForConvertedCounterAndXmin(
        SessionApi api
    )
    {
        var shelfId = Guid.NewGuid();

        await using (var setup = Factory().OpenSession())
        {
            var shelf = new VersionedShelf(shelfId, "Tools");

            shelf.Items.Add(new VersionedShelfItem(Guid.NewGuid(), "Hammer"));
            setup.Add(shelf);
            await setup.Flush(api);

            await Assert.That(shelf.Version).IsEqualTo(new Revision(0));
            await Assert.That(await ShelfVersionAsync(shelfId)).IsEqualTo(0L);
        }

        await using (var first = Factory().OpenSession())
        await using (var second = Factory().OpenSession())
        {
            var firstShelf = (await first.Get<VersionedShelf, Guid>(api, shelfId))!;
            var secondShelf = (await second.Get<VersionedShelf, Guid>(api, shelfId))!;

            await Assert.That(firstShelf.Version).IsEqualTo(new Revision(0));
            await Assert.That(secondShelf.Version).IsEqualTo(new Revision(0));

            firstShelf.Items.Add(new VersionedShelfItem(Guid.NewGuid(), "Saw"));
            await first.Flush(api);

            await Assert.That(firstShelf.Version).IsEqualTo(new Revision(1));
            await Assert.That(await ShelfVersionAsync(shelfId)).IsEqualTo(1L);
            await Assert
                .That(await ChildCountAsync("versioned_shelf_items", "shelf_id", shelfId))
                .IsEqualTo(2L);

            secondShelf.Items.Add(new VersionedShelfItem(Guid.NewGuid(), "Chisel"));

            var stale = await Assert
                .That(async () => await second.Flush(api))
                .Throws<StaleObjectStateException>();

            await Assert.That(stale!.EntityType).IsEqualTo(typeof(VersionedShelf));
            await Assert
                .That(await ChildCountAsync("versioned_shelf_items", "shelf_id", shelfId))
                .IsEqualTo(2L);
        }

        await using (var remover = Factory().OpenSession())
        {
            var shelf = (await remover.Get<VersionedShelf, Guid>(api, shelfId))!;

            await remover.Initialize(api, shelf.Items);
            shelf.Items.RemoveAt(0);
            await remover.Flush(api);

            await Assert.That(shelf.Version).IsEqualTo(new Revision(2));
            await Assert.That(await ShelfVersionAsync(shelfId)).IsEqualTo(2L);
            await Assert
                .That(await ChildCountAsync("versioned_shelf_items", "shelf_id", shelfId))
                .IsEqualTo(1L);
        }

        var stampedId = Guid.NewGuid();
        RowVersion initialXmin;

        await using (var setup = Factory().OpenSession())
        {
            var shelf = new StampedShelf(stampedId, "Archive");

            shelf.Items.Add(new StampedShelfItem(Guid.NewGuid(), "Volume 1"));
            setup.Add(shelf);
            await setup.Flush(api);

            initialXmin = shelf.Version;
            await Assert
                .That(initialXmin)
                .IsEqualTo(new RowVersion(await XminAsync("stamped_shelves", stampedId)));
        }

        await using (var first = Factory().OpenSession())
        await using (var second = Factory().OpenSession())
        {
            var firstShelf = (await first.Get<StampedShelf, Guid>(api, stampedId))!;
            var secondShelf = (await second.Get<StampedShelf, Guid>(api, stampedId))!;

            await Assert.That(firstShelf.Version).IsEqualTo(initialXmin);

            firstShelf.Items.Add(new StampedShelfItem(Guid.NewGuid(), "Volume 2"));
            await first.Flush(api);

            await Assert.That(firstShelf.Version).IsNotEqualTo(initialXmin);
            await Assert
                .That(firstShelf.Version)
                .IsEqualTo(new RowVersion(await XminAsync("stamped_shelves", stampedId)));
            await Assert
                .That(await ChildCountAsync("stamped_shelf_items", "shelf_id", stampedId))
                .IsEqualTo(2L);

            secondShelf.Items.Add(new StampedShelfItem(Guid.NewGuid(), "Volume 3"));

            var stale = await Assert
                .That(async () => await second.Flush(api))
                .Throws<StaleObjectStateException>();

            await Assert.That(stale!.EntityType).IsEqualTo(typeof(StampedShelf));
            await Assert
                .That(await ChildCountAsync("stamped_shelf_items", "shelf_id", stampedId))
                .IsEqualTo(2L);
        }
    }

    private SessionFactory Factory() => Factory(NpgsqlProvider.Create(database.DataSource));

    private static SessionFactory Factory(DatabaseProvider provider) =>
        SessionFactory.Create(provider, catalog =>
        {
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
            catalog.Add<
                FixedRevisionNotePersistence,
                FixedRevisionNote,
                Guid,
                FixedRevisionNoteSnapshot
            >();
            catalog.Add<VersionedShelfPersistence, VersionedShelf, Guid, VersionedShelfSnapshot>();
            catalog.Add<
                VersionedShelfItemPersistence,
                VersionedShelfItem,
                Guid,
                VersionedShelfItemSnapshot
            >();
            catalog.Add<StampedShelfPersistence, StampedShelf, Guid, StampedShelfSnapshot>();
            catalog.Add<
                StampedShelfItemPersistence,
                StampedShelfItem,
                Guid,
                StampedShelfItemSnapshot
            >();
            catalog.AddStructConversion<RowVersion, uint, RowVersionConverter>();
            catalog.AddStructConversion<Revision, long, RevisionConverter>();
        });

    private static async ValueTask<IList<T>> List<T>(ICriteria<T> criteria, SessionApi api)
        where T : class => api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

    private async Task<Guid> SeedStampedAsync(string body)
    {
        var id = Guid.NewGuid();

        await ExecuteAsync("INSERT INTO stamped_notes VALUES ($1, $2)", id, body);

        return id;
    }

    private async Task ExecuteAsync(string sql, params object[] parameters)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        }

        await command.ExecuteNonQueryAsync();
    }

    private async Task<long> CountAsync(string table, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT count(*) FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<string?> BodyAsync(string table, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT body FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (string?)await command.ExecuteScalarAsync();
    }

    private async Task<long> RevisionAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT revision FROM revision_notes WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<long> FixedRevisionAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT revision FROM fixed_revision_notes WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<long> ShelfVersionAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT version FROM versioned_shelves WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<long> ChildCountAsync(string table, string column, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT count(*) FROM {table} WHERE {column} = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private async Task<uint> XminAsync(string table, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            $"SELECT xmin::text FROM {table} WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter { Value = id });

        return uint.Parse(
            (string)(await command.ExecuteScalarAsync())!,
            CultureInfo.InvariantCulture
        );
    }

    private async Task<ValidatedSchema> SchemaAsync(string ddl)
    {
        var name = $"cv_{Guid.NewGuid():N}";
        var schema = PostgreSqlSchemaName.From(name);

        await using (
            var create = database.DataSource.CreateCommand(
                $"""
                CREATE SCHEMA {schema.Quoted};
                SET search_path TO {schema.Quoted};
                {ddl}
                RESET search_path;
                """
            )
        )
        {
            await create.ExecuteNonQueryAsync();
        }

        var pool = NpgsqlTenantSchema.CreateDataSource(database.ConnectionString, schema);

        return new ValidatedSchema(name, pool, database.DataSource);
    }

    private sealed class ValidatedSchema(
        string name,
        NpgsqlDataSource pool,
        NpgsqlDataSource server
    ) : IAsyncDisposable
    {
        public DatabaseProvider Provider { get; } = NpgsqlProvider.Create(pool);

        public async ValueTask DisposeAsync()
        {
            await pool.DisposeAsync();

            await using var drop = server.CreateCommand($"DROP SCHEMA \"{name}\" CASCADE");

            await drop.ExecuteNonQueryAsync();
        }
    }
}
