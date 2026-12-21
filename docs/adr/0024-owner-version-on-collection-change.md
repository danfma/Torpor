# ADR-0024: A collection change increments the owner's version, in a guard phase before the rest of the flush

- **Status:** Accepted; slices 1–5 implemented, except the lock-order-across-ranks PostgreSQL scenario of slice 4 (it needs a deterministic interleaving inside one flush, which no scenario helper offers yet). Accepted by the owner (2026-12-09, PR #71), after three review rounds the same day.
  - **Authority.** The owner approved the goal: "Siga com sua recomendação", that is, increment the owner's version when a collection it owns changes, before the collection's writes. The way it is done here is the supervisor's design after three review rounds, submitted to the owner with this ADR: the leading phase of owner guards, the two-statement shape for an owner that also changed columns, and the `VersionWrite` seam.
  - **Round 1:** the stale owner must be found before its children are sent on a batching provider too (P7). The per-entry flag lives in `EntityEntryTable`.
  - **Round 2:** the rank-by-rank walk was withdrawn, because it breaks a foreign key mapped as a plain field (Decision 3, "Alternatives"). The global order is unchanged, and a new first phase sends a version-only update of each owner whose collection changed, verified before anything outside that phase is sent.
  - **Round 3:** the owner's later column update in the same flush is not version-checked (the guard already wrote and locked the version in the same transaction), so the counter advances once per flush. `GuardedVersion` is dropped. The write kind is `WriteKind.VersionOnly` and the entry flag is "version due".
- **Date:** 2026-12-09
- **Amends** [ADR-0010](0010-optimistic-concurrency.md) (Decision 5 is reversed: a membership change of a collection now increments and checks the owner's version; its Open question 2 is answered), [ADR-0007](0007-session-delete.md) (Decision 4: the flush gains a leading guard phase before its inserts, updates and deletes, which are unchanged), [ADR-0019](0019-unidirectional-one-to-many.md) (Decision 7, row "Versioned children": "the owner's version is not bumped by membership changes" no longer holds), [ADR-0016](0016-database-generated-version.md) (Decision 5, row "Children under cascade": the owner's `xmin` now moves) and [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (`IEntityPersistence.BindUpdate` accepts an empty change set for a versioned shape and takes a `VersionWrite` mode). The public or generated contracts that change are `EntityStatementSyntax.Update` (internal, but its texts are golden), `IEntityPersistence.BindUpdate` and its generated code, the new public `VersionWrite`, and `OneToManyEdge`: those commits are marked `!`. `WriteKind` is internal; its new value breaks nobody outside Torpor. It corrects the reasoning of [ADR-0020](0020-pessimistic-locking.md) D1 about `LockMode.Force`; Open question 1 here is answered by ADR-0020 Amendment 4.
- **Why now:** the first user measured, on PostgreSQL 18.7 against Torpor `77657b9`, a deadlock between two transactions that add children of the same aggregate root. `ClassGroup` (versioned by `xmin`) owns a key-owning collection of `ClassGroupStaff` (ADR-0019, `.Key("class_group_id")`). Adding a child sends `INSERT class_group_staff`, then `UPDATE class_groups … WHERE id AND xmin`; the root is written only because their domain touches `updated_at` (their `Touch`). Removing a child sends the root's `UPDATE`, then the child's `DELETE`. Two transactions that insert children in opposite orders and then update the root end with `40P01 … while inserting index tuple`. With the root's `UPDATE` first, the second transaction waits on the root's row lock, gets 0 rows (stale), and there is no deadlock. Also, the root's version is checked only when a root column changes: a change in the collection alone checks nothing. The owner (2026-12-09), on the recommendation of NHibernate parity with the owner's write first: "Siga com sua recomendação."
- **Evidence:**
  - **The code at `56e2b08` (`main`):**
    - `src/Torpor/Sessions/Tracking/{FlushOrder,FlushRanks,PendingWriteCursor,WriteKind,PendingWrite,EntityTracker,EntityTrackers,EntityEntryTable}.cs`;
    - `src/Torpor/Sessions/Collections/{CollectionCascadePass,CollectionCascade,CollectionLoader,PersistentBag}.cs`;
    - `src/Torpor/Sessions/Writes/{WriteExecutionFactory,WriteExecution,BatchWriteChecks,BatchInTransaction,AtomicBatch,StatementsInTransaction,AutocommitStatement}.cs`;
    - `src/Torpor.Npgsql/NpgsqlProvider.cs` (`WriteBatching.Atomic` by default), `src/Torpor/Sessions/Associations/OneToManyEdge.cs`, `src/Torpor/Mapping/OneToManyMapping.cs`;
    - `src/Torpor/Sql/Syntax/{EntityStatementSyntax,UpdateStatement}.cs`, `src/Torpor/Sessions/{Session,EntityStatements,IEntityPersistence}.cs`, `src/Torpor.Generators/Mapping/Emission/PersistenceEmitter.cs` (`WriteBindUpdate`).
  - **Diagnostic ids:** from both `AnalyzerReleases.Unshipped.md` and the open ADRs, TORP0064 to TORP0098 are taken or reserved. TORP0060 was never allocated (ADR-0017, "TORP0060 is not allocated") and stays free. This ADR took TORP0099; by the time it was implemented ADR-0023 had used TORP0099 and TORP0100 (`Torpor.Context`), so the implementation uses **TORP0101**.
  - **NHibernate 5.7.1, observed** with throwaway probes (not committed) in `tests/Torpor.Reference.NHibernate`: `postgres:18-alpine`, Npgsql 11.0.0, `PostgreSQL83Dialect`, hbm mapping by field, assigned `Guid` ids. The project's `StatementLog` interceptor recorded the statements, and each variant had its own two tables.
  - **PostgreSQL, observed** with throwaway two-connection `psql` probes on `postgres:18-alpine` (18.4; the first user measured 18.7). The batched path was observed with a throwaway console app on Npgsql 11.0.0 that sends `NpgsqlBatch`es on two connections (P7).
  - Facts are marked **observed** (probe item), **documented** or **reasoned**.

## Context

### NHibernate (observed)

An owner `Group` (`id`, `version` or `xmin`, `name`) with a bag of `Staff` (`id`, `name`, `group_id`), `cascade="all-delete-orphan"`. The **inverse** variant maps `<many-to-one>` in the child and `inverse="true"`; the **key-owning** variant maps `<key column="group_id" not-null="true" update="false"/>`, no reference in the child (ADR-0019's variant 3). The counter version is `<version type="int">`, seeded at 5; the `xmin` version is `<version column="xmin" type="Int32" generated="always" insert="false">` (ADR-0016's mapping). Each step runs in a transaction on a loaded owner unless stated.

| # | Step | Counter version, inverse and key-owning (the same statements) |
|---|---|---|
| H1 | Add a child | child `INSERT`, **then** `update groups set version = ?, name = ? where id = ? and version = ?`; version 5 → 6 in the database and in memory |
| H2 | Remove a child | `update groups set version = ?, name = ? where id = ? and version = ?`, **then** `delete from staff where id = ?`; 5 → 6 |
| H3 | Add a child and change `name` | child `INSERT`, then **one** `update groups set version = ?, name = ? …`; 5 → 6 |
| H4 | A new owner with two children, `Save` | owner `INSERT` with version 1, then the children's `INSERT`s; no `UPDATE`; version 1 |
| H5 | Rename a child only | `update staff set name = ? …` only; the owner stays 5 |
| H6 | The row's version set to 6 by another connection after the load, then add a child | commit throws `NHibernate.StaleObjectStateException` ("Row was updated or deleted by another transaction (or unsaved-value mapping was incorrect)"); the child `INSERT` was sent before the failing `UPDATE` |
| H7 | Add a child, `Flush()`, add another, commit | each flush sends child `INSERT` then owner `UPDATE`; 5 → 7 |
| H8 | Remove a loaded child and add it back (inverse) | only the owner `UPDATE`; 5 → 6 |

- **H9 (observed). `optimistic-lock="false"` on the bag** (inverse and key-owning): H1 and H2 send the child's statement only and the version stays 5; H3 still sends one `UPDATE` with the version (5 → 6), because the owner's own column changed.
- **H10 (observed). A database-generated version (`xmin`) is never incremented by a collection change.** Add: child `INSERT`, then `select xmin from groups where id = ?`, no `UPDATE`, `xmin` unchanged (786 → 786). Remove: the same `select`, then the child `DELETE`, `xmin` unchanged. H6's stale owner (rewritten behind with `SET name = name`): the commit **succeeds**, nothing detects it. Add and change `name`: child `INSERT`, `update groups set name = ? where id = ? and xmin = ?`, then the `select`. Inverse and key-owning alike.
- **H11 (observed). An unversioned owner:** add and remove send the child's statement only; add and change `name` send the child `INSERT`, then `update groups set name = ? where id = ?`.
- **H12 (observed, by reflection).** Mapping by code: `ICollectionPropertiesMapper` inherits `IEntityPropertyMapper`, whose `OptimisticLock(bool)` is `optimistic-lock` of the collection.

So NHibernate's default **increments and checks** a counter owner's version for every membership change of an inverse or a non-inverse collection (ADR-0010 Decision 5 had observed the inverse half), merges it with the owner's own update, skips it for a new owner and for a child's own changes, and lets a collection opt out. Its **order is its action queue's**: inserts, then updates, then collection writes, then deletes; so an added child is inserted **before** the owner's row is touched (H1, H6, H7) and a removed one deleted after it (H2). For `xmin` it does nothing (H10).

### PostgreSQL (observed)

Tables `groups (id int primary key, name text, updated_at timestamptz)` and `staff (id serial primary key, group_id int not null references groups, person int not null, unique (group_id, person))`, READ COMMITTED.

- **P1. A self-assignment of the key rewrites the row.** `UPDATE groups SET id = id WHERE id = 1 RETURNING xmin`: one row, `xmin` 755 → 756. In a transaction, `… WHERE id = 1 AND xmin = <current> RETURNING xmin` returns the new `xmin`; a second statement in the same transaction with the **old** value affects 0 rows; with the **current** value it matches and returns the same `xmin` (765, then 765). `ADR-0016` P1 observed the same for `SET name = name`.
- **P2. It takes the no-key lock.** A holds the row after `SET id = id` in an open transaction: `pgrowlocks` shows `No Key Update`; B's `INSERT INTO staff (group_id, …) VALUES (1, …)` succeeds at once under `lock_timeout = '1s'` (the row's `xmax` becomes a multixact `{No Key Update, For Key Share}`); B's `UPDATE groups SET name = 'x' WHERE id = 1` fails with `canceling statement due to lock timeout`. PostgreSQL compares the key's old and new values: an unchanged key is not a key update (ADR-0020 N7 and its manual quotation: `FOR NO KEY UPDATE` is what an `UPDATE` that changes no key column takes).
- **P3. It is a HOT update.** After two such statements, `pg_stat_user_tables` reports `n_tup_upd = 2`, `n_tup_hot_upd = 2`: no index entry is written.
- **P4. It fires no foreign-key cascade.** A table `notes (group_id int references groups on update cascade)`: after `UPDATE groups SET id = id WHERE id = 2` the referencing row's `xmin` is unchanged (792 → 792).
- **P5. The reported deadlock, reproduced (today's order).** A and B read the root's `xmin`; A inserts `(1, 1)`, B inserts `(1, 2)`, A inserts `(1, 2)` (waits on B's unique tuple), B inserts `(1, 1)`: A gets `ERROR: deadlock detected`, `CONTEXT: while inserting index tuple (0,3) in relation "staff_group_id_person_key"`. B goes on to update the root (`… AND xmin = '785' RETURNING xmin` → 787).
- **P6. The root first.** A and B read `xmin` 785; A sends `UPDATE groups SET id = id WHERE id = 1 AND xmin = '785' RETURNING xmin` (→ 789); B sends the same statement; A inserts `(1, 1)` and `(1, 2)` and commits; B's statement then reports `UPDATE 0`, and B's transaction is healthy (its next `SELECT` runs). Two rows in `staff`. That B's statement waited for A is P2's result for a second writer of the row.
- **P7. A batch does not stop at a 0-row update (Npgsql 11.0.0, `NpgsqlBatch`).** Same tables; A, in a transaction, sends one batch `UPDATE groups SET id = id WHERE id = 1 AND xmin = $1 RETURNING xmin; INSERT (1, 1); INSERT (1, 2)` and stays open. B, in a transaction, sends the same root update with the same `xmin`, then `INSERT (1, 2); INSERT (1, 1)`:
  - **as one batch:** B is still waiting after 1 s; when A commits, B's root update affects 0 rows, the batch goes on, and B fails with `PostgresException 23505` (`duplicate key value violates unique constraint "staff_group_id_person_key"`), not with a stale outcome. This is what Torpor's `BatchInTransaction` does with any batch that holds the root's write and the children's;
  - **the root update in a batch of its own, then the children** (the guard phase's shape, Decision 3): B sends the root update alone and is still waiting after 1 s; when A commits, its `RecordsAffected` is 0, B rolls back, and the children are never sent. Two rows in `staff` either way (A's).
- **Documented** (PostgreSQL manual, *CREATE TRIGGER*): a row-level `UPDATE` trigger fires for every updated row whatever the values, and `UPDATE OF column` fires when the column is a target of `SET`. Under REPEATABLE READ the second writer of P6 fails with `40001` instead of `UPDATE 0` (ADR-0016 P1, **observed** there).

### Torpor today

- **The flush order** (`FlushOrder`, `PendingWriteCursor`, ADR-0007 Decision 4): the kinds `Insert`, `Update`, `Delete` in that order, each across all trackers (ascending rank for inserts and updates, descending for deletes). A loaded root's `UPDATE` therefore follows every child `INSERT` and precedes every child `DELETE`: the first user's two orders.
- **Updates after every insert is load-bearing.** A rank knows only `ManyToOne` references and key-owning collections (`FlushRanks`). A foreign key mapped as a plain field is not in the graph, and Torpor recommends exactly that to break a cycle: "Map the key of a reference as a plain field instead" (`FlushRanks`' cycle message; ADR-0008). Such a key may point at a row inserted in the same flush, and that is safe only because every insert precedes every update.
- **The update decision** (`EntityTracker.NeedsWrite`): a loaded entry is updated when `TPersistence.Changes` is not empty; the collection is not consulted. `EntityStatementSyntax.Update` and the generated `BindUpdate` both reject an empty change set.
- **The collection signal** (`CollectionCascadePass.CascadeMembership`): for a new or loaded owner, a bag with `Modified` false is skipped; a modified one is touched, persisted and orphan-checked. `Modified` is set by every mutation of the bag, and for a bag wrapped around a list (`PersistentBag.Adopt`). It is cleared by `Accepted` after a successful flush.
- **The executions** (`WriteExecutionFactory.Pick`):
  - one write outside a transaction: `AutocommitStatement`;
  - one write in a transaction, or several on `WriteBatching.None`: `StatementsInTransaction`, which verifies each statement before preparing the next;
  - several writes in a transaction, or several with an update or a delete outside one (ADR-0019 Decision 6): `BatchInTransaction`, which runs the whole batch and only then captures and verifies the affected rows;
  - several insert-only writes outside a transaction: `AtomicBatch`.

  Npgsql batches by default (`WriteBatching.Atomic`).

## Decision 1: which changes increment the owner's version

- **A membership change of a collection of a loaded, versioned owner increments and checks the owner's version in the same flush** (H1, H2, H8). The trigger is that the owner's bag is `Modified` when the cascade pass visits it in `CascadeMode.Loaded`. This covers:
  - additions (a new or a tracked child);
  - removals (orphans) and `Clear`;
  - a re-added member (H8: no net change, still a write, as NHibernate does);
  - a member queued on an uninitialized bag;
  - a replaced list that the pass adopts where ADR-0009 allows it. Under orphan deletion, a replaced list of a loaded owner is refused, as today.
- **Both forms of one-to-many** trigger it:
  - **key-owning** (ADR-0019): the first user's case;
  - **inverse** (ADR-0009/0013): NHibernate parity (H1–H3 are identical for both forms). The version guards the aggregate whichever table holds the key, and the cost is the same statement. A model whose inverse collection should not contend on its root opts out per collection (Decision 5).
- **Not triggered by:**
  - a **new owner** (`CascadeMode.Added`): its `INSERT` creates the version (H4);
  - a **removed owner**: its `DELETE` checks its version, after its children's deletes (ADR-0007), as today;
  - a **child's own change** (a renamed child, H5): the bag is not modified. Open question 3 holds the alternative;
  - a collection mapped with `.OptimisticLock(false)` (Decision 5, H9);
  - an **unversioned owner**: there is no version to increment (H11). **No guard is sent** for ordering or locking. It would be a write NHibernate does not send, on every collection change, to an owner that asked for no concurrency control. A unit of work that must serialize on an unversioned root locks it (`LockMode.UpgradeNoKey`, ADR-0020). Open question 2.
- **The owner's own changes are a second statement, not a second increment** (H3 sends one statement; D4):
  - The guard (Decision 2) writes and checks the version, in the guard phase (Decision 3).
  - When the owner also changed columns (the first user's `Touch` of `updated_at`), those go in the ordinary update phase. That `UPDATE` sets the columns with **neither a version assignment nor a version predicate** (Decision 2, "The owner's column update after its guard"). The guard already wrote and verified the version in the same transaction, and holds the row's lock until it ends.
  - So the owner gets two `UPDATE`s in that flush and one increment (Decision 7).
- **Every flush counts separately** (H7): two flushes in one transaction, each with a membership change, send two guards. The counter goes 5 → 7. For `xmin`, the second guard matches the transaction's own value and returns it again (P1).

## Decision 2: the guard statement, and the version after it

The guard is `EntityStatementSyntax.Update` with **an empty change set**. Today an empty set throws; it now means "write the version only" for a versioned shape, and still throws for an unversioned one, which never asks.

| Version | Statement | Parameters |
|---|---|---|
| Counter (`Version<int\|long>`) | `UPDATE "class_groups" SET "version" = $1 WHERE "id" = $2 AND "version" = $3 [AND "tenant_id" = $4]` | next version, key, current version, tenant |
| Generated (`xmin`, ADR-0016) | `UPDATE "class_groups" SET "id" = "id" WHERE "id" = $1 AND "xmin" = $2 [AND "tenant_id" = $3] RETURNING "xmin"` | key, current version (`int4`), tenant |

- **The counter's statement** is the ordinary versioned update with no changed column: `WithNextVersion` of an empty assignment list. It is NHibernate's `Force` shape (ADR-0020 L3: `update t set version = ? where id = ? and version = ?`). NHibernate's collection bump rewrites every column (H1: `set version = ?, name = ?`) because its updates are not dynamic; Torpor writes only the version, as it writes only changed columns (D3).
- **`xmin` cannot be assigned** (ADR-0016: `cannot assign to system column "xmin"`). So the statement rewrites a column to itself, which writes a new row version and with it a new `xmin` (P1).
  - **The column is the first key column of the shape** (`_shape.KeyOrdinals[0]`). Today that is the only one, as the generator emits `_identity.Columns.Single()`; when composite keys arrive, any key column would do, and the rule is the first.
  - The key is always mapped and never in `Changes`, so the statement exists for every entity, whatever its other columns.
  - `SET "id" = "id"` is valid SQL: a target may be assigned an expression over the row's own columns, here itself. PostgreSQL sees the key unchanged, so:
    - it takes `FOR NO KEY UPDATE`, and other transactions' inserts of rows that reference the root are not blocked (P2);
    - the update is HOT (P3);
    - an `ON UPDATE CASCADE` foreign key does nothing (P4).
  - What it costs that a non-key column would not, both recorded in the XML docs:
    - an `UPDATE OF "id"` trigger fires (**documented**);
    - a role whose column-level `UPDATE` privileges exclude the key cannot send it (**documented**, PostgreSQL *GRANT*; not probed).
  - **Rejected: a lock instead of a write** (`SELECT key … WHERE key AND xmin FOR NO KEY UPDATE`). It verifies the version and serializes this flush, but leaves `xmin` unchanged (ADR-0020 N3). A second session that loaded the same `xmin` would still match after this one commits: no increment, so no conflict for the other side. NHibernate's semantics is an increment.
- **Binding.** The generated `BindUpdate` binds, after the changed columns, what it binds today: the counter's next version, the key, the current version. An empty change set therefore needs no new member: the generated code drops its "needs at least one changed column" guard for a versioned shape and keeps it for an unversioned one. The tracker appends the tenant as for every update. `EntityStatements.Update(ColumnSet)` renders and caches the empty set's text like any other set (first use, per-set cache).
- **The owner's column update after its guard.** A guard and the same owner's column update always run in the same transaction. A flush with both holds two writes, one of them checked, so `WriteExecutionFactory.Pick` sends it to the execution for several writes in a transaction (`(true, true)`, or `(true, false) when HasCheckedWrite`). The guard's row lock (P2) lasts until that transaction ends, so nothing else can change the row in between. The column update therefore needs no version predicate and must not increment again:
  - **The statement:** `UPDATE "class_groups" SET <changed columns> WHERE "id" = $k [AND "tenant_id" = $t] [RETURNING "xmin"]`. It still checks its affected rows (0 rows is stale: ADR-0019 Decision 6, for instance a row made invisible by row-level security between the two statements). For `xmin` it still returns the version, which within the transaction equals the guard's (P1).
  - **The seam, named for the capability:** "this update is not version-checked, because the version was already written in this transaction".
    - **`VersionWrite`** is a public enum in `Torpor.Sql`, next to `ColumnSet` (it was `Torpor.Sessions` in the first version, which made `Torpor.Sql.Syntax` import `Torpor.Sessions`), `[EditorBrowsable(EditorBrowsableState.Never)]` as `CollectionCascade` is, because generated code names it. Its values are `Checked = 0` (today's update: set the next counter value and check the current one, or check `xmin`) and `AlreadyWritten`.
    - **`BindUpdate` gains it:** `BindUpdate(TEntity entity, ColumnSet changes, VersionWrite version, ParameterSink sink)`. With `AlreadyWritten`, the generated code binds the changed columns and the key, and no version.
    - **`EntityStatementSyntax.Update(ColumnSet, VersionWrite)`** renders the matching text, and `EntityStatements` caches it per change set and mode.
    - `LockMode.Force` (Open question 1) was built without this seam (ADR-0020, Amendment 4): a column update after a forced increment is an ordinary checked update.
  - **Which mode a write gets:** the tracker passes `AlreadyWritten` for an `Update` of an entry whose version-due flag is `Writing` (its guard was sent in this flush), and `Checked` otherwise. No value flows from the returned-version slot into the binding.
  - **On acceptance** (`AcceptWrites`), as today: one `AdvanceVersion` for the counter (the guard's increment), and for `xmin` the last value returned for the entry.
  - **On rejection** (`RejectWrites`), nothing was written to the member, so the in-memory version stays the old one (ADR-0010 Decision 2), and the returned values are forgotten (`ForgetReturnedVersion`).
- **Affected rows: 0 rows is `StaleObjectStateException`** (ADR-0019 Decision 6: every update is checked), naming the owner. Because the guard phase is verified before anything else is sent (Decision 3), the stale outcome is raised **before any statement outside the guard phase** is sent, in every write execution (several guards share one batch: a stale one fails the flush with the others already sent and rolled back) (NHibernate sends the child first, H6). The flush fails as any stale flush does (ADR-0010 Decision 4): writes back to pending, the user's transaction rollback-only (or the supplied session discarded, ADR-0018), the implicit transaction rolled back.

## Decision 3: the guard phase

### The order

```text
today:      INSERT …, UPDATE …, DELETE …
this ADR:   [GUARD …]  |  INSERT …, UPDATE …, DELETE …        ("|": verified before what follows is sent)
```

- **The flush gains one leading phase, the owner guards.** It yields one version-only update per loaded, versioned entry whose version-due flag is `Due` (Decision 1), across the trackers in ascending rank. When the root and a versioned child that owns its own collection both changed membership, both guards are in the phase.
- **Everything after it is today's flush, unchanged:** every insert, then every update, then every delete, each in rank order (ADR-0007 Decision 4). Inserts still precede every update, so a key mapped as a plain field keeps pointing at rows inserted earlier in the flush.
- **Why a guard first breaks nothing:** a version-only update changes no column the database could check against another row. The counter's sets the version; `xmin`'s sets the key to itself (P4: no cascade, no key change). So it references no row that a later insert creates, whatever the ranks say.
- **The order of the owner's statements:**
  - Adding children: guard, children's `INSERT`s, then the owner's column `UPDATE` if any.
  - Removing children: guard, the owner's column `UPDATE` if any, then the children's `DELETE`s.

  Either way, the owner's row is locked and its version verified before any child row is touched.

### Where it lives in the code

- **`WriteKind` gains `VersionOnly`.** The kind is named for the write, not the feature. It tells a guard apart from the same owner's later column update by kind, not by inspecting changes:
  - `ChecksRows(VersionOnly)` is true (it is not an insert);
  - `ReturnsVersion(VersionOnly)` is true for a generated version;
  - `PrepareWrite` binds it as `BindUpdate(entity, ColumnSet.Empty, VersionWrite.Checked, sink)` with `_statements.Update(ColumnSet.Empty, VersionWrite.Checked)`.
- **`FlushOrder`**'s kind sequence becomes `VersionOnly, Insert, Update, Delete`; `VersionOnly` walks the trackers forwards, like inserts. **`PendingWriteCursor`** needs no new state: it already walks (step, position, next entry), and its lookahead (`HasNext`, `HasCheckedWrite`) sees guards like any checked write.
- **The "version due" flag lives in `EntityEntryTable`**, beside `_unseen`: a byte per entry, grown by `Resize`, which leaves new slots `None` (entry indexes are never reused, so `Append` relies on the zeroed slot), and cleared by `Forget` and `MarkLoaded` only while some flag is set. It has three values:
  - `None`;
  - `Due`: set by the cascade pass;
  - `Writing`: set when `NextWrite(VersionOnly)` marks the guard.

  The table counts the non-`None` entries. The entry's `EntryState` is not touched by the guard: the entry stays `Loaded`, so `NeedsWrite(Update)` sees only its column changes (`Changes` not empty).
- **The seven touch points in the tracker:**
  1. **`NeedsWrite(VersionOnly)`** is true only for `state == Loaded && flag == Due`. A removed owner never guards, even with a flag left over.
  2. **`NextWrite`** gets its own branch for the guard: it sets the flag to `Writing` and increments `_pendingWrites`, and leaves `EntryState` alone. `StateWhileWriting` throws for any kind but the three it knows, and is not called for it.
  3. **`PrepareWrite`** binds the guard (above), and passes `VersionWrite.AlreadyWritten` to an `Update` of an entry whose flag is `Writing`.
  4. **`AcceptWrites`** handles a `Writing` entry that is still `Loaded` (a guard with no column update) like an accepted update: `AdvanceVersion` or the returned `xmin`, then `MarkLoaded` with a new capture. **`MarkLoaded` clears the flag**, for that entry and for one that was also `Updating`.
  5. **`RejectWrites`** returns every guard that is not `None` to `None`, `Writing` or merely `Due` (fix rounds 2 and 3; first it returned `Due`), and releases a pending write only for a guard that was `Writing`; it walks the entries while a write is pending or a guard is flagged, so a failure before the guard phase or inside it leaves nothing behind. The pass makes guards due last, after `VerifyOwnerLinks`, and `FailFlush` makes it forget its recorded owners. Nothing stays flagged after a failed flush: the bags are still `Modified`, so the next flush's cascade pass recomputes the guard, and `IsDirty` stays true through the inspection.
  6. **`MayNeed(VersionOnly)`** reads the table's count, so a tracker with nothing due is skipped, as `MayNeed(Insert)` skips one with no new entry.
  7. **`RequireReturnedVersions`** also requires a returned value for every `Writing` entry of a generated-version tracker, not only for `Inserting` and `Updating` ones (a guard-only entry stays `Loaded`).

  After a successful flush, `IFlushTarget.HasPendingWrites()` (`PendingWrites().HasNext()`, run without the cascade pass by `RejectPendingThenExecute`) is false.
- **The pass records the owners whose membership changed, lazily** (fix round 1; the first version saved and restored a per-owner record around every visit and cost a clean flush 4–6%):
  - `CollectionCascadePass.CascadeMembership` asks the one shared predicate `OwnerVersionChange.IsDue(mode, loader, field)` (loaded owner, `OptimisticLock`, the field as the visit found or adopted it: a modified bag, or a replaced plain list) and, when it says due, appends the owner to a list of the pass. In a flush with no membership change the list stays empty and nothing else runs per owner. `CollectionWriteInspection` asks the same predicate and answers `IsDirty`; the tracker, which knows whether its type has a version, turns that into a write.
  - When the rounds are over the pass hands each recorded owner to the trackers (`ICascadeTrackers.MarkVersionDue`), which make its guard `Due` if they track it as a loaded entity with a version, and the pass keeps in the list only the owners a tracker took. The pass forgets its list when the flush is accepted, when it fails (`Rejected`, called by every rejection path of the session) and when it starts again, so no owner is retained between flushes, and it records each owner once per pass.
  - There is no per-owner record to save or restore: a nested visit (`DeleteOrphans` → `Delete` → a forgotten child's `Enter`) runs in `CascadeMode.Forgotten`, which never asks the predicate.
  - The guard bookkeeping is one component over the entry table (`OwnerGuards`): due, writing, the pending-write count a guard adds beside the entry's own, the version write of the update after it, the returned version it requires.
- **A flush with no guard due does not walk the guard phase.** What the pass recorded is the single source: `Session` starts the cursor after the guard step (`PendingWriteCursor.WithoutGuards`) when the pass's list is empty, so a clean flush pays nothing for the phase. The invariant: **the cascade pass runs before the writes are walked in every flush** (`WriteAll` and its async twin, after `CascadeCollections`); a lookahead with no pass (`HasPendingWrites`) walks the guard phase but finds nothing, because the `Due` flag lives only between the pass and the writes of one flush; as before this ADR, a collection-only change is not a pending write for `HasPendingWrites` (the known limit of `RejectPendingThenExecute`).
- **The executions send the guard phase first, verify it, then the rest:**
  - **`WriteExecution.Fill`** must call `writes.Next()` to find where the phase ends, and that call marks the first write that is not a guard. So `Fill`'s signature changes to return that write: `Fill(batch, binder, ref writes, first, readsVersions, out PendingWrite next)`. The next batch starts from it as its `first`.
  - **The stop rule:** stop when `first` is a guard and the next write is not. There is no rank lookahead and no extra dirty check.
  - **A stale guard** throws before the next batch is sent. The marked-but-unsent write is in a writing state like the guards, so `RejectWrites` returns it to pending with the rest.
  - **`BatchInTransaction`**, and its `ReadingVersions` instance, becomes: fill the guards, execute, capture, verify (`VerifyAndRelease`); then fill and send the rest from `next`, exactly as today. The implicit transaction is begun once, before the first batch. Each batch has its own `BatchWriteChecks`, released before the next fill.
  - **`AtomicBatch`** and **`StatementsInTransaction`** are unchanged: the first never receives a guard, and the second verifies every statement before preparing the next.

| Execution | When it runs with a guard | The guard is verified before anything else is sent because |
|---|---|---|
| `AutocommitStatement` | the guard is the flush's only write (H8: a child removed and re-added, no child statement) | there is nothing else: one statement, no batch, no transaction |
| `StatementsInTransaction` | `WriteBatching.None`, or the guard alone in a transaction | each statement is verified before the next is prepared, and the guards come first |
| `BatchInTransaction` and its `ReadingVersions` instance | a guard and other writes, in a transaction, or outside one with `WriteBatching.Atomic` (a guard is a checked write, so the lookahead of ADR-0019 Decision 6 picks this execution) | the guard phase is a batch of its own, verified before the rest is filled |
| `BatchInTransaction`, `WriteBatching.InTransaction` outside a transaction | a guard and other writes (this provider setting sends every several-write flush here, `BatchedInTransaction`) | the same |
| `AtomicBatch` and its `ReadingVersions` instance | never | it holds no checked write (`RequireNoCheckedWrite`), and a guard is one |

- **Comments that stop being true, rewritten in the slice that changes the code:**
  - `BatchInTransaction`'s summary: "`BEGIN`, the batch, `COMMIT`: three round trips whatever the number of writes" becomes four when a guard phase precedes the rest;
  - `WriteExecution.Fill`'s summary: "from `first` to the last write `writes` finds" becomes "to the end of the guard phase, or to the last write";
  - `FlushOrder`'s and `WriteKind`'s summaries: three kinds;
  - ADR-0007 Decision 4's text, by a header note.

  `BatchWriteChecks` gains no state; if a segment field is ever added, `Release` must reset it with the others (`_writes`, `_count`, `_checksRows`, `_returnsVersions`).

### Alternatives rejected

- **Walk inserts and updates rank by rank** (round 1 of this ADR). It moves an update of a low rank before inserts of a higher rank, which breaks a foreign key that the rank does not know. The blind review's counter-example (round 2): a cycle A → B broken by mapping `B._aId` as a plain field gives rank(B) = 0 and rank(A) = 1. Load a B, add a new A, set `b._aId = a.Id`, flush: `UPDATE B` would precede `INSERT A` and fail with `23503`. The same happens for two types of equal rank linked by a plain key.
- **Move the owner's whole update first** (its columns and the version). Its columns may reference a row inserted later in the flush (a `ManyToOne` or a plain key set to a new entity). The guard escapes this only because it changes no referencing column.
- **Leave the order and only add the version write.** It checks the version but keeps the reported deadlock (P5).
- **One batch, then read `RecordsAffected` after a failure** and report the owner as stale. The children were already sent, with their locks and possibly their own deadlock (P7: `23505`), and whether the provider fills `RecordsAffected` before a failing command is not in the contract.
- **Turn the guard's 0 rows into a server error in SQL** (a CTE that raises). It would be classified as an execution failure, not a stale outcome (ADR-0004, ADR-0010 Decision 4), and it is dialect-specific.
- **Weaken the promise** to "stale before the children only without batching": the first user's provider batches.
- **Check the owner's column update against the version the guard wrote** (round 2's `GuardedVersion`: bind `member + 1` as the current counter, or the guard's returned `xmin`). It needs a value carried from the guard's verification into a later binding, and it increments the counter twice per flush. The guard's lock makes the second check redundant within the transaction, so round 3 drops it.
- **A lock-only guard** (`SELECT key … WHERE key AND version FOR NO KEY UPDATE`, ADR-0020's `VerifyLockedRow`) followed by one versioned update. It puts a reader into the write pipeline's guard phase beside writes, and makes the guard's statement depend on the owner's other changes. With round 3's shape the increment count is already one.

## Decision 4: interactions

| Interaction | Rule |
|---|---|
| Atomic batch (ADR-0019 Decision 6) | A flush with a guard and another write holds a checked write, so an owned session in autocommit sends it through the implicit transaction (`BatchInTransaction`): the guard batch, then the rest, in one transaction that commits or rolls back as a whole. A flush whose only write is the guard is one autocommit statement. |
| Round trips | On a batching provider: one more batch (round trip) per flush that has a guard and other writes. On `WriteBatching.None`: one more statement per guarded owner. |
| Tenancy (ADR-0013) and row-level security | The tenant predicate is appended as for every update. A root hidden by row-level security affects 0 rows: stale (ADR-0019 Decision 6), before anything else is sent. |
| Pessimistic locks (ADR-0020) | A root locked by `Get(id, Upgrade)` or `Get(id, UpgradeNoKey)` in the same transaction is guarded under its own lock, without waiting. The lock does not change `xmin` (ADR-0020 N3), so the guard matches. |
| REPEATABLE READ or SERIALIZABLE | The second writer's guard fails with `40001` (a server error, ADR-0016 Decision 5) instead of 0 rows. The flush fails through ADR-0004's failure path (rollback-only, or a supplied session discarded). Nothing after the guard phase was sent. |
| Supplied connection (ADR-0018) | Every flush is in the supplied transaction. A stale guard discards the session, as any stale write does. |
| `FlushMode.Auto`, `HasPendingWrites` | A membership change becomes a guard when a flush runs the cascade pass, as a child's insert does today. The flag is cleared on acceptance (`MarkLoaded`), so after a successful flush `HasPendingWrites` is false and a stream outside a transaction is allowed. After a failed flush nothing is flagged (a rejected flush forgets every guard), so the guard alone is not a pending write; `IsDirty` stays true through the inspection. |
| Session context and repositories (ADR-0023) | Nothing: repositories call the session. |
| Owned children of owned children | Each owner is decided on its own bag. A grandchild added to a child's bag guards the child (if versioned), not the root (**reasoned** from H5: NHibernate's rule is per collection and its owner; not probed for two levels; Open question 3). |

## Decision 5: the opt-out, `.OptimisticLock(false)` on the collection

```csharp
OneToMany<AuditEntry>("_audit")
    .Key("class_group_id")
    .Cascade(Cascade.All | Cascade.DeleteOrphans)
    .OptimisticLock(false);   // appending an entry neither increments nor checks the group's version
```

- **`OneToManyMapping<TChild>.OptimisticLock(bool)`** uses NHibernate's name (`optimistic-lock` in hbm, `OptimisticLock(bool)` in mapping by code, H12) and default (`true`). `false` restores today's behaviour for that collection: no guard for its membership changes (H9). The owner's own changes still increment the version through the ordinary update (H9).
- **`OneToManyEdge` gains `bool OptimisticLock = true`.** The generator emits `OptimisticLock: false` as a named argument only when the mapping says so (as `OwnsKey`, ADR-0019 Amendment 10). `CollectionLoader` exposes it beside `Cascade`.
- **TORP0101** (error, `Torpor.Mapping`): the argument of `.OptimisticLock(...)` is not a compile-time constant (the rule TORP0036 applies to `Cascade`). On an unversioned owner the setting has no effect and is accepted silently, as NHibernate accepts it.
- **No session option.** A per-session switch would make one mapping mean two concurrency contracts depending on who opened the session; the decision belongs to the aggregate's mapping. NHibernate has none.

## Decision 6: the deadlock, and what remains

- **Removed (observed for the statements, P5 against P6 and P7).** Two transactions that add children of the same versioned root each send the root's guard first, alone.
  - The second waits on the first's row lock (P2) before sending anything else.
  - When the first commits, the second's guard affects 0 rows, and Torpor throws `StaleObjectStateException` before any of its other statements is sent. That holds on a batching provider too, because the guard phase is its own batch: P7 shows `23505` when the guard shares a batch with the children, and a clean stale outcome when it does not.
  - The cycle of P5 (each transaction waiting on the other's unique index tuple) needs both to have inserted a child, which the root's lock now prevents.
- **What changes for the user:**
  - Two such transactions are **serialized** by the root's row. Under READ COMMITTED the second fails as stale and must be retried in a new session (NHibernate's semantics, H6). Under REPEATABLE READ or SERIALIZABLE it fails with `40001`.
  - Two transactions that **only** add children of the same root now also contend on the root, by design: that is the version check.
- **What remains (reasoned, not probed):**
  - **Writers that do not guard the root:** raw SQL, another application, a collection mapped `.OptimisticLock(false)`, an unversioned owner (whose own `UPDATE` stays after the inserts, today's order). Among them, P5's deadlock is still possible.
  - **Several guarded owners of one type are guarded in entry (load) order, not key order.** The deadlock fix is guaranteed for **one guarded owner per transaction**: two transactions that guard A and B loaded in opposite orders can still end in `40P01` (Open question 4 covers a deterministic order; nothing is sorted now).
  - **Two roots written in opposite orders** (each tracker guards its entries in tracking order) can still deadlock on the root rows (`40P01`); Open question 4.
  - **Lock order across ranks** (found by the blind review). Guards come before every update, so the order in which a session locks rows of two ranks now depends on which owners it guards. Session S1 guards O1 (rank 1: a versioned child that owns a collection) and then updates the columns of R (rank 0). Session S2 guards R and then updates the columns of O1. S1 locks O1 then R, S2 locks R then O1, and one of them ends with `40P01`. Without guards, both would update R then O1, in rank order. Slice 4 pins the outcome; Open question 4.
  - **Deleting a root:** its children's deletes come first (the foreign key requires it) and the root's `DELETE` last, with no guard. Two transactions deleting the same root wait on the first child row, and the second gets 0 rows (stale), unless they delete its children in different orders.
- **Other transactions' inserts of rows that reference the root are not blocked** by the guard (P2: `FOR NO KEY UPDATE`). A flush that only guards the root does not stop unrelated child inserts that bypass Torpor; it does not serialize them either.

## Decision 7: cost

- **One `UPDATE` of one row per loaded versioned owner whose collection membership changed**, in every such flush; none for a new or a removed owner, an unversioned owner, a child-only change or a `.OptimisticLock(false)` collection. For `xmin` it is a HOT update with no index write (P3), and its `RETURNING` read uses the path ADR-0016 built.
- **A second `UPDATE` for an owner that also changed columns:** the guard, then the column update without a version check (Decision 2). This is the first user's `Touch` case, so they pay two root statements per such flush, with **one** increment (H3 parity for the version, not for the statement count).
- **One more round trip** on a batching provider for a flush that has a guard and other writes (the guard batch is its own); one more statement per guard on `WriteBatching.None`.
- **The root's row lock is held from the guard to the end of the transaction:** concurrent writers of the same aggregate are serialized. That is the purpose.
- **CPU:** an owner is recorded only when its membership changed (one predicate on the field, nothing per owner otherwise), and a flush whose pass recorded no owner skips the guard phase altogether (`PendingWriteCursor.WithoutGuards`), so a clean flush pays two field reads for the feature; `MayNeed(VersionOnly)` reads one counter per tracker only when the phase is walked.
- **Measurement:** the ADR's filters (`*UnversionedLoadModifyFlush*`, `*InsertMany*`, `*CascadePass*`) plus `InitializedBagFlushBenchmarks` and a flush with one guard, three launches each, interleaved with the base. The cloud sandbox (`scripts/run-benchmarks-cloud.sh --compare`) costs credits, so the implementation ran them locally, A/B against `7fbec32` in a temporary worktree, and says so in `docs/benchmarks/0017-owner-guard.md`. A regression is reported, not blocking.
- **Follow-up (#98, 2026-12-21):** re-measured in cloud sandboxes against `7fbec32` (3 interleaved
  rounds each); commit `c1ebd19` eliminated the full-flush regression (-1.12% to -37.22% P50 across
  all `Flush` rows). See `docs/benchmarks/0017-owner-guard.md`.

## Decision 8: diagnostics

| Id | Rule |
|---|---|
| TORP0101 | The argument of `OneToMany(...).OptimisticLock(...)` is not a compile-time constant |

Nothing else: whether an owner is versioned is already a fact of its mapping, and the guard is a run-time consequence of a membership change.

## Decision 9: implementation slices, in order, with their tests

Each test is written first and seen failing for the stated reason. Every session call is tested sync and async. Mutation checks follow `tasks/lessons.md`: the mutated text changed, the mutated build at 0 errors, at least one test failing, then restored and rebuilt. Generator tests assert that `GeneratorRunResult.Exception` is null.

### Slice 1: the guard statement and the `VersionWrite` binding (`feat(sql)!`)

- **Code:**
  - `EntityStatementSyntax.Update(changes, VersionWrite)`: the empty set with `Checked` for a counter and for a generated version (it still throws for an unversioned shape), and any set with `AlreadyWritten` (no version assignment, no version predicate, `RETURNING "xmin"` kept for a generated version);
  - `VersionWrite`, and `BindUpdate`'s new parameter in the contract, the generator and every hand-written persistence in the tests;
  - `EntityStatements` caches per set and mode.
- **Golden texts:** both rows of Decision 2's table, and the `AlreadyWritten` update of a counter and of an `xmin` entity, each with and without a tenant predicate, and with a schema-qualified table.
- **Generator tests:**
  - `RuntimeContractTests.BindUpdateRejectsAnEmptyColumnSet` is narrowed to an unversioned entity;
  - a versioned entity's `BindUpdate(empty, Checked)` binds next version, key and current version (counter), or key and the `int4` version (`xmin`);
  - `BindUpdate(changes, AlreadyWritten)` binds the changed columns and the key and no version, for both kinds;
  - every existing call passes `Checked`, and its bindings are unchanged.
- **Mutations:**
  1. render the generated version's empty update without `RETURNING` → the golden test fails;
  2. bind the version under `AlreadyWritten` → the binding test fails.

### Slice 2: the guard phase (`feat(sessions)!`)

- **Code:**
  - `WriteKind.VersionOnly`; the version-due flag in `EntityEntryTable`; `FlushOrder`'s leading kind; the seven touch points of Decision 3;
  - `AcceptWrites`/`RejectWrites` for guards;
  - `Fill`'s `out next` and its stop rule; the `BatchInTransaction` loop; the comments of Decision 3.
- **Cursor and table tests:**
  - `PendingWriteCursorTests` gains a scripted tracker with a due guard. The walk is "VersionOnly parents:…, Insert parents:…, Insert children:…, Update parents:…, Update children:…, Delete children:…, Delete parents:…".
  - The existing `WalksInsertsThenUpdatesThenDeletesAcrossTheTrackers` is unchanged.
  - `MayNeed(VersionOnly)` is false when no entry is due.
  - `Append`, `Forget`, `Resize` and `MarkLoaded` leave the flag `None`.
  - `RejectWrites` returns `Writing` or `Due` to `None` and releases a pending write only for `Writing`;
  - `NeedsWrite(VersionOnly)` is false for a `Removed` entry whose flag is `Due`;
  - `RequireReturnedVersions` throws for a `Writing` guard-only entry of an `xmin` tracker that got no returned value.
- **Execution tests** (`CheckedBatchExecutionTests`, `VersionReadingTests`, `AtomicBatchTests` style), with `WriteBatching.Atomic` and `WriteBatching.InTransaction`, with and without `ReadingVersions`:
  - a guard followed by an insert → two batches, the first holding the guard alone;
  - the guard scripted to 0 rows → `StaleObjectStateException`, and **the second batch is never sent** (the fake records one batch). The first non-guard write, marked by `Fill`'s `Next()` but not sent, is back to pending after the failure;
  - two guards of two trackers → one guard batch with both;
  - a guard alone → one statement, autocommit outside a transaction, no batch;
  - no guard → one batch, as today;
  - on `WriteBatching.None`, the guard statement is verified before the next is prepared;
  - `AtomicBatch` never receives a guard.
- **The column update after a guard:**
  - a guard and a column update of the same entry → the column update is bound with `AlreadyWritten` (no version parameters);
  - after acceptance, the counter has advanced by one, and `xmin` holds the column update's returned value.
- **Failure after the guard** (sync and async, `Atomic` and `InTransaction`, with and without `ReadingVersions`): the guard verifies, then a scripted server error on the next batch (the child's `INSERT`) leads to:
  - every write of the flush, guard included, back to pending;
  - the returned `xmin` not adopted (the in-memory version is the old one);
  - the implicit transaction rolled back, the user's made rollback-only, a supplied session discarded;
  - a retry sending the guard again.
- **Mutations:**
  1. let `Fill` run past the guard phase → the "second batch never sent" tests fail;
  2. do not clear the flag in `MarkLoaded` → the `HasPendingWrites` test of slice 3 fails;
  3. adopt the returned version before acceptance → the failure-after-guard test fails;
  4. pass `Checked` to the column update after a guard → the binding test fails (and, on PostgreSQL, slice 4's two-statement scenario goes stale).

### Slice 3: the guard on a membership change (`feat(collections)!`)

- **Code:** the pass's lazy list of due owners and the trackers' `MarkVersionDue` (fix round 1; first built as a `BeginOwner`/`EndOwner` record); `OneToManyMapping.OptimisticLock`, `OneToManyEdge.OptimisticLock`, `CollectionLoader.OptimisticLock`; TORP0101. `SessionVersioningTests.ChangingACollectionDoesNotWriteOrBumpTheOwner` is inverted. `SessionDeleteTests.AFlushWritesInsertsThenUpdatesThenDeletesAcrossTypes` and every ADR-0008 ordering test stay unchanged.
- **Fake database, for a counter and an `xmin` owner, key-owning and inverse:**
  - add a child → the guard, then the child's `INSERT`; the in-memory version advanced (counter +1, `xmin` the returned value);
  - remove → the guard, then the child's `DELETE`;
  - `Clear`;
  - remove and re-add the same child → the guard alone, **one statement, no batch** (autocommit outside a transaction; one statement inside one);
  - add a child and change a column → the guard, the child's `INSERT`, then the owner's column `UPDATE` without version assignment or predicate; the counter +1;
  - a new owner with children → no guard;
  - a removed owner → the children's `DELETE`s, then the owner's, no guard;
  - a child's rename → no guard;
  - an unversioned owner → no guard;
  - `.OptimisticLock(false)` → no guard; with a column change, the ordinary update only;
  - a stale owner (0 rows) → `StaleObjectStateException` naming the owner, **no other statement sent**, the writes back to pending, the user's transaction rollback-only, a supplied session discarded. A retry after the row matches again sends the guard and the `INSERT`;
  - two flushes in one transaction → two guards;
  - a tenant-column owner's guard carries the tenant.
- **Two levels:**
  - a root and a versioned child that owns its own collection, each with a membership change → both guards in the guard phase, before any insert;
  - a change only in a grandchild (the child's bag) → a guard for the child, none for the root.
- **Removed owners:**
  - a loaded versioned owner with a changed bag, deleted as an orphan in the same pass (its own owner's bag dropped it) → no guard, only its `DELETE`, not stale (for `xmin` and for a counter);
  - a flush whose guard failed (stale), then the owner deleted, then a flush → no guard, only the `DELETE`.
- **`FlushMode.Auto`:** a membership change, then a criteria query → the flush before the query sends the guard.
- **The pass's record:**
  - two loaded owners, only the first one's bag changed → one guard, for the first;
  - an owner with two collections, only the second changed → a guard (the OR);
  - a loaded owner whose modified bag orphans a member whose deletion cascades into a nested `Enter` of another owner (a forgotten new child that owns a collection) → the outer owner keeps its guard, and the nested owner gets none.
- **Pending state:** after a membership change and a successful `Flush()`, `HasPendingWrites` is false and a stream outside a transaction runs (`RejectPendingThenExecute` does not refuse it); after a failed flush the guard alone is not a pending write (nothing stays flagged), so `HasPendingWrites` is true only if other column or child writes remain.
- **Generator:**
  - TORP0101 for a non-constant argument;
  - `OptimisticLock: false` emitted only when mapped, so the edge emission of an owner without `.OptimisticLock` is unchanged;
  - `.OptimisticLock(false)` on an unversioned owner's collection compiles with no diagnostic, and its membership change sends no guard (Open question 5's default, pinned).
- **Mutations:**
  1. never record the change → the add/remove tests fail;
  2. record it for a new owner → the new-owner test fails;
  3. ignore `OptimisticLock` → the opt-out test fails;
  4. reset the record in `Enter` without save and restore → the nested test fails;
  5. drop the `state == Loaded` condition of `NeedsWrite(VersionOnly)` → the removed-owner tests fail.

### Slice 4: PostgreSQL scenarios, JIT and Native AOT

- **Setup:** `tests/Torpor.Npgsql.Scenarios`, run by the sealed subclasses in `Torpor.Npgsql.IntegrationTests` and `Torpor.Npgsql.AotTests`. Two sessions on two connections, with `lock_timeout` set so a regression fails instead of hanging. The tables are the first user's: a root versioned by `xmin`, a second root type with a counter, a key-owning child with `UNIQUE (root_id, person)`, and an inverse child.
- **Batching:** every scenario runs with the default `NpgsqlProvider` (`WriteBatching.Atomic`) and with `WriteBatching.None`.
- **The reported scenario:**
  - Sessions A and B load the same root. A adds children p1 then p2, and B adds p2 then p1. Each flushes in its own transaction, with the steps interleaved as in P5.
  - The outcome, pinned with both batching settings: exactly one commit and one `StaleObjectStateException` from B's flush, **never `40P01`, never `23505` from this race**; the database holds A's children only.
  - The same with the root's column changed in both sessions (two root `UPDATE`s each), for the counter root, and for the inverse child.
- **Version movement:** adding a child moves the root's `xmin` (read by raw SQL before and after) and moves the counter by one. A second session that loaded the root before that commit is stale on its next flush that guards or updates the root.
- **A plain-field key** (the counter-example of Decision 3): a type B with `_aId` mapped as a plain field and a new A inserted and referenced in the same flush, while B's owner is guarded → no `23503`.
- **The lock strength:** while A holds the root after a guard, a raw `INSERT` of a referencing row by connection B succeeds at once (P2).
- **Row-level security** (the `RowSecurity` fixture: `FORCE ROW LEVEL SECURITY`, a `NOBYPASSRLS` role, a supplied session): a loaded root made invisible by changing `app.tenant_id`, then a child added → `StaleObjectStateException` naming the root, and no child row written.
- **Pessimistic lock, then guard:** `Get(id, LockMode.Upgrade)` and, in a second run, `Get(id, LockMode.UpgradeNoKey)` of the root, add a child, flush → the guard matches without waiting (`lock_timeout` set), the child is inserted, and the root's `xmin` moved.
- **REPEATABLE READ:** the reported scenario with both sessions supplied over `IsolationLevel.RepeatableRead` transactions → B's flush fails with `PostgresException` `40001`, no child row of B is written, and B's session is discarded (ADR-0018 Decision 5).
- **Two flushes in one transaction, `xmin`:** add a child, `Flush()`, add another, commit → two guards. The second matches the transaction's own `xmin` (P1), and the session's in-memory `xmin` equals the row's after the commit.
- **Lock order across ranks** (Decision 6): a root R (rank 0) and a versioned child O1 (rank 1) that owns a collection. S1 changes O1's collection and R's column; S2 changes R's collection and O1's column. The steps are interleaved so that each session holds its guard before the other's column update, with `lock_timeout` above `deadlock_timeout`. The outcome is pinned: exactly one commit, and the other session's flush fails with `PostgresException` `40P01`; nothing is half-written.
- **Opt-out:** a `.OptimisticLock(false)` collection leaves the root's `xmin` unchanged.

### Slice 5: docs

- **XML docs:** on `OptimisticLock`; on `OneToMany` (the version rule); on `StaleObjectStateException` (a collection change can raise it for the owner); on `BindUpdate` (the empty set of a versioned shape, and `VersionWrite.AlreadyWritten`); on `xmin` guards (the key in `SET`, triggers, column privileges).
- **The specification's concurrency paragraph.**
- **ADR headers:** ADR-0007, ADR-0010, ADR-0016 and ADR-0019 point here, and ADR-0010 Decision 5 and its deviations row are marked superseded.

## Deviations from NHibernate

| # | NHibernate | Torpor | Why |
|---|---|---|---|
| D1 | An added child is inserted before the owner's version update (H1, H7); a stale owner is found after the child's `INSERT` was sent (H6) | A guard phase first: the owner's version-only update, sent alone and verified before anything else of the flush | Removes the reported deadlock (P5, P6) and finds the stale owner before any other statement, batched or not (P7). Decided by the owner and the supervisor (2026-12-09) |
| D2 | A database-generated version (`xmin`) is not incremented by a collection change, and a stale owner commits undetected (H10) | `UPDATE … SET <first key> = <first key> WHERE key AND xmin RETURNING xmin` | The first user's roots are versioned by `xmin`; the owner decided the increment for both kinds |
| D3 | The bump rewrites every column (`set version = ?, name = ?`, H1) | The version only (`SET "version" = $1`), or the key to itself for `xmin` | Torpor's updates write changed columns only |
| D4 | An owner that changed columns and membership gets one `UPDATE`, version +1 (H3) | Two statements, one increment: the guard, then the column update without a version check | The guard must precede the inserts and reference nothing; the column update may reference rows those inserts create (Decision 3); the guard's lock makes a second check redundant |
| D5 | Stale owner: `StaleObjectStateException` | The same name, Torpor's type (ADR-0010) | Unchanged |

## Consequences

- The first user's flushes guard the root first, alone, and verify it. Their deadlock becomes a stale outcome for the second transaction, which retries. Their `Touch` costs a second root statement per such flush (one increment).
- A change of a collection alone is now a concurrency check on its owner, as in NHibernate: two sessions adding lines to one order conflict, and so do one adding a line and another changing the order; one of them fails.
- The global order of inserts, updates and deletes is unchanged: plain-field keys, triggers and tests that pin the order are not affected.
- **Breaking:**
  - `IEntityPersistence.BindUpdate` takes a `VersionWrite` and must accept an empty change set for a versioned shape, so hand-written persistence does not compile until it does;
  - `VersionWrite` is a new public type, and `OneToManyEdge` gains a member;
  - a flush that changes only a collection of a versioned owner now sends one more statement and can throw `StaleObjectStateException`.
  - Not breaking: `WriteKind.VersionOnly` (an internal enum).
- **Triggers fire on every membership change.** A guard is a real `UPDATE` of the owner's row, for both kinds of version, so row-level `UPDATE` triggers (audit, a trigger that sets `updated_at`) fire whenever a collection the owner versions changes, even when no column of the owner changed.
- `xmin` roots get a statement that names the key in `SET`: `UPDATE OF "id"` triggers fire, and column-level privileges must allow it.

## Open questions (for the owner)

1. **`LockMode.Force`** (NHibernate's explicit increment: `Lock(entity, LockMode.Force)` sends `update t set version = ? where id = ? and version = ?` at once, ADR-0020 L3). **Answered (owner, 2026-12-10): built, as recommended, by [ADR-0020](0020-pessimistic-locking.md) Amendment 4.** One deviation from the text below: it does not use `VersionWrite.AlreadyWritten` for later column updates. It keeps no transaction-scoped state, and a later column update is an ordinary checked update that increments again, as in NHibernate.
   - ADR-0020 D1 left it out because it "cannot apply to `xmin`, which the database owns, and [is] a statement shape the counter version does not have". Both reasons are corrected here: a version-only write of `xmin` exists (Decision 2, P1, P2), and this ADR adds the shape for both kinds.
   - What is left is whether an explicit increment is worth a public `LockMode` value: for a unit of work that changes children only through their own updates (Open question 3), or one that wants the root's row and version at once without a column change.
   - **Recommendation:** add it after this ADR, as `LockMode.Force` on `Lock` and on a tracked `Get`, reusing Decision 2's statement and its stale rule; not on a miss or a criteria.
   - **How it would be built:** `LockMode.Force` is immediate, as NHibernate's is: on `Lock` and on a tracked `Get` it sends the version-only statement at once and applies the same stale rule, reusing Decision 2's statement and the `AlreadyWritten` seam for later column updates. It does not use the deferred `OwnerGuards` flags: "guards due" stays a fact owned by the collection pass.
   - **Default:** not built; this ADR does not decide it.
2. **An unversioned owner: a guard** (`SET key = key`, no version) on a membership change, to take the root's row lock first. **Recommendation:** no (Decision 1); lock the root with `UpgradeNoKey` where serialization matters, or map `xmin`, which costs no column. **Default:** nothing sent.
3. **A child's own change increments the owner** (aggregate-wide versioning: renaming a `ClassGroupStaff` would increment `ClassGroup`), and a grandchild's change the root. **Recommendation:** no, NHibernate parity (H5); an explicit `Force` (Open question 1) covers the unit of work that needs it. **Default:** only membership changes of the owner's own collections.
4. **Lock order.** Two related risks: two roots written in opposite orders, and the cross-rank inversion between guards and column updates (Decision 6). Possible fixes: a deterministic order of the rows of one type (for example by key), or sending an owner's column update right after its guard when it references no row inserted in the flush. **Recommendation:** not now: each costs a sort or a per-write analysis and changes the statement order; slice 4 pins today's outcome (`40P01` for one session, a clean commit for the other); revisit if a user reports it. **Default:** tracking order (ADR-0007), guards before every update.
5. **`.OptimisticLock(false)` on an unversioned owner's collection:** a warning instead of silence. **Recommendation:** silence (NHibernate's). **Default:** accepted without a diagnostic, pinned by a slice 3 test.
