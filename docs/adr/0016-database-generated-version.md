# ADR-0016: A database-generated version (PostgreSQL's `xmin`)

- **Status:** Accepted and implemented (2026-12-08) on branch `feat/xmin-concurrency`, in the eight slices listed under *Implementation slices*. The deviations found while implementing are in *Amendments from the implementation* below.
- **Date:** 2026-12-08
- **Amends** [ADR-0010](0010-optimistic-concurrency.md) (whose header points here; this answers its Open question 1 for `xmin`). Its counter version (`Version<int|long>`) is unchanged. This ADR adds a second kind of version that the database sets and Torpor only reads and checks.
- **Amends** [ADR-0004](0004-dialect-binding-and-runtime-contract.md) and [ADR-0006](0006-query-runtime-contract.md); both headers point here. A write execution can now read rows that a write returns, not only the rows it affected (`FlushProfile.ReadsVersions`, a `ReadingVersions` instance of each execution). `InsertStatement` and `UpdateStatement` gain an optional `RETURNING` column list. `IEntityPersistence` gains one `static abstract` member, `AcceptGeneratedVersion`, and `EntityShape` a seven-parameter `Create` overload. Every implementer changes, so the commits are marked `!`.
- **Amended by** [ADR-0024](0024-owner-version-on-collection-change.md) (2026-12-09): Decision 5, row "Children under cascade": a membership change of a loaded owner versioned by `xmin` now moves the owner's `xmin`, through a guard (`SET <key> = <key> … RETURNING "xmin"`).
- **Amended by** [ADR-0030](0030-converted-versions.md) (2026-12-11): Decision 1 (`VersionMapping<T>` gains `ConvertedBy`, and `Version<T>` loses `where T : struct`, which partly revokes the removal of converters on versions), Decision 6 (TORP0056 also accepts a `uint?` and a struct converted to `uint`, nullable or not; TORP0122 and TORP0123 are new) and Amendment 2 (`Version<uint?>` can be written, and a null version means "not persisted yet").
- **Why now:** the owner approved it as the second step for the first pilot. The pilot's tables have no version column and rely on `xmin` today.
- **Evidence:** the code at `5213274` (`origin/main`): `src/Torpor/Mapping/ClassMapping.cs`, `ColumnMapping.cs`, `src/Torpor/Sql/EntityShape.cs`, `src/Torpor/Sql/Syntax/{EntityStatementSyntax,InsertStatement,UpdateStatement}.cs`, `src/Torpor/Sql/Dialects/PostgreSqlDialect.cs`, `src/Torpor/Sessions/IEntityPersistence.cs`, `src/Torpor/Sessions/Tracking/EntityTracker.cs`, `src/Torpor/Sessions/Writes/*`, `src/Torpor.Npgsql/Binding/NpgsqlParameterBinder.cs`, `src/Torpor.Generators/Mapping/**`, both `AnalyzerReleases.Unshipped.md` (highest id in use: TORP0044 in the mapping generator, TORP0032 in the domain one). Three throwaway probes, not committed, were run on 2026-12-08 against `postgres:18-alpine` (PostgreSQL 18.7, arm64):
  - **P1:** SQL through `psql`.
  - **P2:** a console app on Npgsql 11.0.0, with both `NpgsqlSlimDataSourceBuilder` and `NpgsqlDataSource.Create`.
  - **P3:** a console app on NHibernate 5.7.1 with `NpgsqlDriver`, whose statements were recorded through an `IInterceptor`, plus the same app on EF Core with Npgsql.EntityFrameworkCore.PostgreSQL 10.0.4.

  Every fact below is marked **observed** (with its probe), **documented** (with its source) or **reasoned**.

## Context

The pilot detects concurrent updates with PostgreSQL's `xmin` system column. It has no version column to map with `Version<int|long>`, and it should not need a migration to get one.

Facts that shape the design:

- **What `xmin` is.** `xmin` is a system column of type `xid` on every table. It holds the id of the transaction that wrote the current row version (documented: PostgreSQL manual, *System Columns*). Npgsql reads it as `uint` on both data source builders (**observed**, P2: `GetFieldValue<uint>` returns the value, and `GetFieldType` is `System.UInt32`, including `4294967295`).
- **When it changes.** Every `UPDATE` of the row writes a new version, so `xmin` changes even when no value changes: `UPDATE t SET name = name` moved it from 754 to 755 (**observed**, P1). `SELECT … FOR UPDATE` does not change it (**observed**, P1). Inside one transaction, an insert and a later update of the same row both leave the transaction's own id: 757 and then 757 (**observed**, P1). An update inside a savepoint gets the subtransaction's id: 758, then 759 in the savepoint (**observed**, P1). `VACUUM (FREEZE)` does not change the value read back: 755 and 759 before and after (**observed**, P1). That matches PostgreSQL 9.4 and later, which freeze by setting a flag rather than overwriting `xmin` (documented: the 9.4 release notes).
- **It cannot be written.** `INSERT … (…, xmin)` fails with `column "xmin" of relation "t" does not exist`, and `UPDATE t SET xmin = …` fails with `cannot assign to system column "xmin"` (**observed**, P1). `SELECT *` does not return it, while `SELECT t.*, t.xmin` and a quoted `"xmin"` do (**observed**, P1/P2).
- **Only equality is defined.** PostgreSQL 18 defines exactly four operators on `xid`: `xid = xid`, `xid = int4` (`xideqint4`), `xid <> xid` and `xid <> int4` (**observed**, P1, `pg_operator`). `xid < xid`, `xid = oid` and `xid = bigint` do not exist, and there is no cast from `oid` or `bigint` to `xid` (**observed**, P1). Ids are 32 bits and wrap around, so only equality means anything.
- **Npgsql cannot bind a `uint` as it stands.** An `NpgsqlParameter<uint>` without `NpgsqlDbType` or `DataTypeName` throws `InvalidCastException: Writing values of type 'System.UInt32' is not supported for parameters having no NpgsqlDbType or DataTypeName` on both builders (**observed**, P2). This is the binder Torpor uses (`NpgsqlParameterBinder.Add<T>` creates exactly that parameter), so `Add<uint>` fails today. Two parameters do work for `xmin = $1`, on both builders and for every 32-bit value (**observed**, P2):
  - `NpgsqlParameter<uint> { DataTypeName = "xid" }`;
  - `NpgsqlParameter<int>` holding `unchecked((int)value)`, through `xid = int4`. `'4294967295'::xid = -1` and `'2147483648'::xid = int.MinValue` are both true.
- **`RETURNING` works for every write we need.** `INSERT … RETURNING xmin` and `UPDATE … RETURNING xmin` return the new value. An `UPDATE … RETURNING` that matches no row returns an empty result set with one field, and `RecordsAffected` is 0 (**observed**, P1/P2).
  - In an `NpgsqlBatch` run with `ExecuteReader`, only the commands that have `RETURNING` produce result sets, in batch order. `NextResult` skips the plain `INSERT`, `UPDATE` and `DELETE`. `DbBatchCommand.RecordsAffected` is still right for every command once the reader is consumed: a batch of six gave `1,1,1,0,1,1` and three result sets, one of them empty (**observed**, P2).
  - For a single command, `ExecuteReader` on a write without `RETURNING` gives `FieldCount == 0`. `RecordsAffected` is right after the reader is disposed (**observed**, P2).
- **The write pipeline reads no results today.** Every execution (`AutocommitStatement`, `StatementsInTransaction`, `BatchInTransaction`, `AtomicBatch`) calls `ExecuteNonQuery` and looks only at affected rows (ADR-0010, Decision 3).
- **How racing writers behave.** Under READ COMMITTED, a second writer's `UPDATE … WHERE id = $1 AND xmin = $old` waits for the first writer's row lock. After the first commits, it re-checks the new row version and affects 0 rows (**observed**, P1: `UPDATE 0`, and the winner's value stays). Under REPEATABLE READ, the second writer fails with `could not serialize access due to concurrent update` (SQLSTATE 40001) instead (**observed**, P1).
- **NHibernate maps `xmin` as a database-generated version** (`generated="always"`, or in mapping-by-code `Version(…, m => m.Generated(VersionGeneration.Always))`). The probes found:
  - `VersionGeneration` has `Never` and `Always`, and `IVersionMapper` has `Type`, `UnsavedValue`, `Insert` and `Generated` (**observed**, P3, by reflection).
  - With `<version name="_rowVersion" column="xmin" type="Int32" generated="always" />`, with or without `insert="false"`, NHibernate 5.7.1 sends `INSERT INTO tickets (name, id) VALUES (?, ?)` and then `SELECT ticket_.xmin … WHERE ticket_.id=?`.
  - An update sends `UPDATE tickets SET name = ? WHERE id = ? AND xmin = ?` and then the same `SELECT`. A delete sends `DELETE FROM tickets WHERE id = ? AND xmin = ?` and nothing after it.
  - Outside a transaction it still re-reads, as a separate autocommit statement.
  - An insert and an update in one transaction leave the same value (783 → 783).
  - An update or delete after a raw `UPDATE … SET name = name` throws `NHibernate.StaleObjectStateException` (all **observed**, P3).
  - NHibernate 5.7.1 cannot map a `uint` version: saving fails with `PropertyAccessException … Unable to cast object of type 'System.Int32' to type 'System.UInt32'`, because the seed is an `Int32` (**observed**, P3). NHibernate users therefore map `xmin` as `int`, which binds `int4` and works through `xid = int4`. Reading a value above `int.MaxValue` into that `int` would overflow (**reasoned** from `Convert.ToInt32`, not observed).
- **EF Core reads the value back with `RETURNING`.** Npgsql.EntityFrameworkCore.PostgreSQL maps `uint` with `IsRowVersion()` to `xmin`. It sends `INSERT … RETURNING xmin;` (two inserts in one batch) and `UPDATE … SET name = @p0 WHERE id = @p1 AND xmin = @p2 RETURNING xmin;` (**observed**, P3).

## Decision 1: the mapping DSL

```csharp
public sealed class CustomerMapping : ClassMapping<Customer>
{
    public CustomerMapping()
    {
        Table("customers");
        Id<CustomerId>("_id").ConvertedBy<CustomerIdConverter, Guid>();
        Field<string>("_name");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
        // or, for an auto-property: Version(customer => customer.RowVersion).Column("xmin").Generated(VersionGeneration.Always);
    }
}
```

- **NHibernate's vocabulary.** `Version` (ADR-0010) plus `Generated(VersionGeneration)`, after mapping-by-code's `IVersionMapper.Generated` and `<version generated="always">`.
- **New public enum `Torpor.Mapping.VersionGeneration { Never = 0, Always = 1 }`.** NHibernate's names and members. `Never` is the counter of ADR-0010, the same as omitting `Generated`. `Always` means the database sets the version on every insert and every update; Torpor never writes it, it reads it back.
- **`Version` returns a new `VersionMapping<TVersion>`** (public, sealed, in `Torpor.Mapping`, private constructor, every member throwing `MappingIsCompiled.Error()` like `ColumnMapping<T>`). It has `Column(string)`, `DeclaredOn<TDeclaring>()` and `Generated(VersionGeneration)`, each returning the same `VersionMapping<TVersion>`, and it has no `ConvertedBy`. Both `Version` overloads change their return type from `ColumnMapping<TVersion>` to `VersionMapping<TVersion>`. That is a public break (`!`), although source that only chains `.Column`/`.DeclaredOn` still compiles.
  - **Why a type of its own:** `Generated` means something only on a version, as in NHibernate, where `IVersionMapper` is separate from `IPropertyMapper`. On `ColumnMapping<T>` it would need a diagnostic for every other member kind.
  - **What else changes with it:** a converter on a version, which TORP0038 rejected, is now a compile error (CS1061). TORP0038 keeps its id and now reports only a counter whose type is not a non-nullable `int` or `long` (Decision 6).
- **`Generated(VersionGeneration.Always)` requires a non-nullable `uint` member and the column `xmin`** (TORP0056). `uint` is the type Npgsql reads `xid` into (Context) and the type EF Core users already have. The column must be named `xmin` exactly, because the binding of Decision 3 depends on the column being of type `xid`. A trigger-maintained version column of another type is not covered (Open question 1). The column is never implied: without `.Column("xmin")`, the default name (`_rowVersion` → `row_version`) is reported by TORP0056.
- **The argument of `Generated` must be a compile-time constant of `VersionGeneration` with a defined value** (TORP0058, like TORP0036 for `Cascade`). Calling `Generated` twice is the existing repeated-setting error (TORP0013).
- **A version is at most one per entity**, generated or not (TORP0039, unchanged).
- **A system column mapped as anything but a generated version is an error** (TORP0057). The system columns are `xmin`, `xmax`, `cmin`, `cmax`, `ctid` and `tableoid`. This covers `Id`, `Field`, `Property`, a component column, `TenantId`, a `ManyToOne` foreign key, and a counter `Version`. Torpor would insert or update such a column, and PostgreSQL refuses it (Context). The names are compared with case-sensitive ordinal equality, because Torpor quotes identifiers: `"XMIN"` is an ordinary user column. This is the diagnostic for "a generated version that is written to". The other ways to write it are already errors: a second member on the same column is TORP0006 (duplicate column), and a second mapping of the same member is TORP0008.

## Decision 2: the shape and the statements

- **`EntityShape` learns that the version is generated.**
  - A new public overload `Create(TableName table, ReadOnlySpan<string> columns, ReadOnlySpan<string> keyColumns, string? versionColumn, string? tenantColumn, Type? tenantProviderType, bool versionGenerated)` takes the new parameter. The existing six-parameter overload forwards `versionGenerated: false`.
  - `versionGenerated: true` with `versionColumn: null` throws `ArgumentException` (parameter `versionGenerated`).
  - A new public property `bool IsVersionGenerated` is `true` only for such a shape.
  - The shape stays database-agnostic: it does not know the column is `xmin`; the generator enforces that.
- **The `SELECT` statements are unchanged.** The version column is in the select list like any column, so `SelectById`, criteria and collection selects read `"xmin"`.
- **`INSERT` leaves the version out and returns it.** The column list is every column except the version, in ordinal order, and the statement ends with `RETURNING "xmin"`. Parameters number the inserted columns consecutively from `$1` in that order. Example, shape `["id", "xmin", "name", "note"]`: `INSERT INTO "ledgers" ("id", "name", "note") VALUES ($1, $2, $3) RETURNING "xmin"`.
- **`UPDATE` sets the changed columns, checks the version and returns the new one.**
  - Form: `SET <changed columns> WHERE <key> AND "xmin" = $m [AND <tenant> = $t] RETURNING "xmin"`. There is no assignment to the version.
  - Parameter order: the changed columns in ascending ordinal order, then the key, then the current version, then the tenant (bound by the tracker, as today).
  - `Update` still rejects the version ordinal in the changed set.
  - Example: `UPDATE "ledgers" SET "name" = $1, "note" = $2 WHERE "id" = $3 AND "xmin" = $4 RETURNING "xmin"`.
- **`DELETE` is the counter's** (ADR-0010): `WHERE <key> AND "xmin" = $n [AND <tenant> = $t]`, with no `RETURNING`.
- **The AST: a `RETURNING` list, not a new node.** `InsertStatement.Into` and `UpdateStatement.Of` gain an optional trailing parameter `ReadOnlySpan<ColumnReference> returning = default`. They copy it and reject a null element or a repeated column, with the same checks and messages as `columns`. Each statement exposes `ReadOnlySpan<ColumnReference> Returning`, empty when there is none. `PostgreSqlDialect` writes ` RETURNING <list>` after `VALUES (…)` and after the `WHERE` clause, with the list rendered like the insert's column list.
  - **No new `ISqlDialect` member.** A third-party dialect that ignores `Returning` breaks only generated versions, and it breaks loudly (Decision 4: "the write returned no version"), never silently.
  - **Binary break:** the new optional parameter changes the signatures of the two factory methods (`!`).
- **Counter and unversioned shapes render exactly the same SQL as before.** The existing golden statements of `EntityStatementSyntaxTests` stay unchanged and must still pass.

## Decision 3: binding and the in-memory value

- **The version is bound as `int4`: `sink.Add<int>(unchecked((int)version))`** in the `UPDATE` and `DELETE` predicates. The generated code emits that line itself, through a new `PersistenceEmitter` method used by `BindUpdate` and `BindVersion` when the version is generated, not through `ColumnBinding.Write` (which emits `sink.Add<{ProviderType}>`, i.e. `uint`). PostgreSQL resolves `"xmin" = $n` to `xid = int4` (`xideqint4`), which compares the 32-bit patterns. It matches every `uint` value, including those above `int.MaxValue` (**observed**, P2), under JIT and Native AOT alike, because `int` is a type every binder supports. NHibernate users bind `xmin` the same way (`int4`, Context).
  - **Rejected: a typed `xid` parameter** (`DataTypeName = "xid"`). It needs either a new `IParameterBinder` member, which breaks every binder implementer and puts a PostgreSQL type into the core port, or a silent rule that `Add<uint>` binds `xid`, which would be wrong for any other `uint` column.
  - **Rejected: a cast in the SQL.** No cast reaches `xid` from a type Npgsql can bind without a `DataTypeName` (Context).
- **The insert binds every column except a generated version**, in ordinal order. The member's value before the first flush is ignored: `0` for a new entity, or anything the domain left in it.
- **The new value comes back through `RETURNING`, not a re-read** (Decision 4 compares the two). The execution reads one `uint` per generated-version insert or update, with `reader.GetFieldValue<uint>(0)`. The tracker keeps it until the flush is accepted (Decision 4).
- **Nothing reaches the entity before the whole flush succeeds** (ADR-0010, Decision 2). `AcceptWrites` calls a new `IEntityPersistence` member, `static abstract void AcceptGeneratedVersion(TEntity entity, uint version)`, for each accepted `Inserting` or `Updating` entry of a generated-version tracker, and then captures the snapshot. It is empty for an entity without a generated version. For a generated version, `AdvanceVersion` is emitted empty. `RejectWrites` leaves the member untouched.
  - **Why `uint` appears in the core port.** The type is the generator's rule (TORP0056) and Npgsql's type for `xid`. `IEntityPersistence` and the executions name `uint` and not `xid`, and no PostgreSQL type or name enters `Torpor.Sql` or `Torpor.Sessions`. A second kind of generated version (Open question 1) would change this member's signature, for example to a generic slot. That future break is accepted here, rather than designing an abstraction for a type nobody has asked for.
  - **Why two members and not one `AcceptVersion`.** `AdvanceVersion(entity)` derives the next value from the member, while `AcceptGeneratedVersion(entity, version)` receives a value from the database. Merging them would give the counter an argument it must ignore, and the generated version a body that must not increment.
- **Dirty checking is the counter's:** `Changes` never reports the version, and an entity whose only difference is its version is not written.
- **Generated criteria columns** (`<Entity>Columns`, ADR-0011) **do not include a generated version.** `Column<TEntity, uint>` would bind `uint`, which Npgsql refuses, and would offer `Lt`/`Gt`, which `xid` does not have. Nobody filters by a row version.

## Decision 4: `RETURNING` in the write pipeline (chosen over a re-read)

### The two candidates, against the `DbBatch` pipeline

| | Re-read (`SELECT xmin … WHERE id = $1` after the writes) | `RETURNING xmin` on the write |
|---|---|---|
| Who does it | NHibernate (**observed**: one `SELECT` per inserted or updated entity) | EF Core (**observed**) |
| Read results of writes? | the writes no; the re-read yes (new statement, new reader path) | yes: the execution reads a result set per returning write |
| Race | Outside a transaction the re-read runs after the write commits, so it can read a third transaction's value and silently accept a lost update (**reasoned**; NHibernate re-reads in autocommit, **observed**). It is safe only inside the writes' transaction, where the row lock or the row's invisibility to others holds. | none: the value is the row version this statement wrote |
| Extra round trips per flush (Torpor counts `BEGIN`, the batch and `COMMIT` as three, per `BatchInTransaction`'s documentation) | **+1** for the batched re-reads, **+2** (`BEGIN`, `COMMIT`) for every flush that would otherwise not be in a transaction: a single write in autocommit goes from 1 to 4 (`BEGIN`, write, re-read, `COMMIT`), and an `AtomicBatch` with a generated-version insert from 1 to 4 | **0** for every flush and every execution |
| Code | a new statement per entity, a reader path, and forcing the implicit transaction for flushes that `WriteExecutionFactory` sends outside one today | a `RETURNING` list in two AST nodes, and a reader path in the four executions |

**Decision: `RETURNING`.** It costs no round trips, has no race and needs no transaction. The re-read that the supervisor and the pilot proposed as a starting point would add 1 to 3 round trips to every flush that writes a generated version, plus a transaction around writes that are atomic today. The reader path it needs is the same one `RETURNING` needs. Re-reading also brings back the value the row has when the `SELECT` runs, which is not necessarily the value this write produced. **Extra round trips per flush: zero**, in every execution.

### How the executions read

Today's failure scopes, which this decision keeps:

- `AutocommitStatement` and `AtomicBatch` have a `try` with `sent`. A failure inside it goes to `target.Autocommit.Settle(failure, sent)`, which discards the session when the outcome is unknown. The command or batch is disposed in `finally`. `AutocommitStatement` calls `VerifyAffected` after the `try`, and `AtomicBatch` checks nothing after it.
- `StatementsInTransaction` and `BatchInTransaction` have no `try`. Any exception propagates to the `catch` of `Session.WriteAll`/`WriteAllAsync`, which calls `FailFlush()` (writes back to pending, the user's transaction rollback-only) and rolls the implicit transaction back.

The rules:

- **The counter and unversioned paths send the same commands through the same execute call, with no new per-write call and no new allocation.**
  - `FlushProfile` gains a fourth member, `bool ReadsVersions`. Every construction of `FlushProfile` uses named arguments, in `Session.ProfileOf` and in the existing tests of `WriteExecutionFactoryTests`, which are updated in slice 4.
  - The session fills it with `_trackers.HasGeneratedVersions`. That flag works like `HasCheckedRows`: `EntityTracker` gains `public virtual bool HasGeneratedVersion => false`, the generic tracker overrides it with `_isVersionGenerated`, `FlushOrder.Place` ORs it into a `HasGeneratedVersions` property, and `EntityTrackers` exposes it. It costs one property read per flush.
  - Each of the four executions gets a second stateless singleton beside `Instance`, built from a private constructor flag. `WriteExecution` gains `public abstract WriteExecution ReadingVersions { get; }`, which each execution implements by returning its reading singleton (the reading singleton returns itself). `WriteExecutionFactory.For` picks the execution exactly as its table says today, then returns `pick.ReadingVersions` when `flush.ReadsVersions` is true. The static factories, their fields and `NeedsCheckedWriteLookahead` (a `ReferenceEquals` of two `Instance`s) do not change.
  - `Instance` keeps its commands and its `ExecuteNonQuery` call. It does go through the reshaped `BatchWriteChecks`: `Fill(…, readsVersions: false)`, then `ExecuteNonQuery`, then `CaptureAffected(batch)` and `Verify()` in place of today's `Verify(batch)`. With `readsVersions: false`, `Note` records exactly the `ChecksRows` writes that `StaleWriteChecks` records today, into the one list it allocates today, and only when such a write exists. `CaptureAffected` writes into that list. Nothing else is added on this path. A session that never touched a generated-version type therefore sends the same commands through the same execute calls, as the fake tests of Decision 7 prove.
  - `ChecksRows`, `HasCheckedRows`, `PendingWriteCursor.HasCheckedWrite`, `Session.HasCheckedWrite` and the `ChecksRows` override in `AtomicBatchTests` stay as they are.
- **A new CPU-only question on `EntityTracker`: `public virtual bool ReturnsVersion(WriteKind kind) => false`.** The generic tracker overrides it as `_isVersionGenerated && kind != WriteKind.Delete`, where `_isVersionGenerated` is `TPersistence.Shape.IsVersionGenerated`, cached like `_isVersioned`. Only `ReadingVersions` executions call it, once per write.
- **A new CPU-only acceptance step on `EntityTracker`: `public virtual void VerifyReturnedVersion(in PendingWrite write, int affected, bool returned, uint version)`.** It is called only for a write whose `ReturnsVersion` is true, after `VerifyAffected` for the same write, so a stale update has already thrown. It throws `InvalidOperationException` when `returned` is false. The message names the entity type and says that the database or the dialect returned no generated version, and that a dialect must render `RETURNING`. Otherwise it stores `version` in the tracker's pending slot for `write.Index`.
  - The pending slots are a `uint[]` grown on demand, allocated only by a generated-version tracker on its first stored value. `AcceptWrites` reads them for every `Inserting` or `Updating` entry of such a tracker. Every such entry of an accepted flush has a stored value, because a write without one threw before acceptance.
  - Nothing else reads the slots and nothing clears them: a value is written only after its write passed verification, so a stale value from an earlier failed flush is never accepted in place of a missing one.
- **`returned` means:** the write produced a result set with exactly one field and at least one row, and `version` is that row's `GetFieldValue<uint>(0)`. An insert of 0 rows (a rule or trigger) counts as not returned. A second row cannot occur, because the key is unique; it is not read.
- **Single command, `ReadingVersions`** (`AutocommitStatement`, `StatementsInTransaction`). For each write:
  - When `ReturnsVersion(write.Kind)` is false, the code is today's (`ExecuteNonQuery`).
  - When it is true, the command runs `ExecuteReader`/`ExecuteReaderAsync`. The execution reads `returned` and `version` with `Read`/`ReadAsync`, disposes the reader (`Dispose`/`DisposeAsync`) and takes `affected = reader.RecordsAffected`.
  - In `AutocommitStatement` all of that happens inside the existing `try`, so an I/O failure is settled as now.
  - Then, where `VerifyAffected` runs today, it runs `VerifyAffected(write, affected)` followed by `VerifyReturnedVersion(write, affected, returned, version)`.
- **Batch, `ReadingVersions`** (`BatchInTransaction`, `AtomicBatch`). `StaleWriteChecks` is renamed **`BatchWriteChecks`** (`Torpor.Sessions.Writes`, still a mutable struct local to one execution). Its members:
  - `Note(int position, in PendingWrite write, bool readsVersions)`. With `readsVersions` false it keeps today's rule, recording only `ChecksRows` writes. With it true, it also records writes that `ReturnsVersion`. It still allocates nothing when it records nothing.
  - `bool HasAffectedRowChecks`, which replaces `HasAny` in `AtomicBatch.RequireNoCheckedWrite`, so a generated-version insert does not trip it.
  - `bool ReadsVersions`, true when a recorded write returns a version.
  - `void ReadVersions(DbDataReader reader)` and `ValueTask ReadVersionsAsync(DbDataReader reader, CancellationToken cancellationToken)`. They walk the recorded returning writes in batch order: the first reads the current result set, and each later one calls `NextResult`/`NextResultAsync` first. Once `NextResult` returns false, that write and every later one are recorded as not returned. They store `returned` and `version` per recorded write.
  - `void CaptureAffected(DbBatch batch)`, which copies `BatchCommands[position].RecordsAffected` of every recorded write into the struct.
  - `void Verify()`, which walks the recorded writes in batch order and calls `VerifyAffected` (when `ChecksRows`) and then `VerifyReturnedVersion` (when `ReturnsVersion`). The first exception wins.
  - `Fill` gains the `readsVersions` argument and passes it to `Note`.
- **`BatchInTransaction.ReadingVersions`:** `Fill`. Then, when `checks.ReadsVersions`, `ExecuteReader` → `checks.ReadVersions(reader)` → dispose the reader; otherwise `ExecuteNonQuery`. Then `checks.CaptureAffected(batch)` → `checks.Verify()`. Any exception propagates to `WriteAll`, as today.
- **`AtomicBatch.ReadingVersions`:**

  ```text
  batch = CreateBatch(); sent = false
  try:
      checks = Fill(batch, binder, ref writes, first, readsVersions: true)
      RequireNoCheckedWrite(checks)            // HasAffectedRowChecks; before anything is sent
      OpenFor(batch); sent = true
      if checks.ReadsVersions: using reader = batch.ExecuteReader(); checks.ReadVersions(reader)
      else: batch.ExecuteNonQuery()
      checks.CaptureAffected(batch)            // before the finally disposes the batch
  catch failure: Autocommit.Settle(failure, sent); throw
  finally: DisposeQuietly(batch)
  try: checks.Verify()                         // outside the Settle scope
  catch InvalidOperationException: Autocommit.DiscardApplied(); throw
  ```

  The async form is the same with the `Async` calls.
- **A missing version after an autocommit write discards the session.** In `AutocommitStatement` and `AtomicBatch` the write has already committed. Returning it to pending, as ADR-0010 does for a negative row count, would let the next flush insert the same row again. So these two executions call a new `AutocommitOutcome.DiscardApplied()`, which calls the session's discard action, before rethrowing an `InvalidOperationException` thrown by `VerifyReturnedVersion`.
  - In `AutocommitStatement` only the `VerifyReturnedVersion` call is wrapped. `VerifyAffected` keeps ADR-0010's behaviour: a negative count throws without discarding, and a 0-row update throws `StaleObjectStateException` before `VerifyReturnedVersion` runs.
  - In `AtomicBatch`, `checks.Verify()` can throw only from `VerifyReturnedVersion`, because `RequireNoCheckedWrite` admits no `ChecksRows` write. So the whole call is wrapped, as the pseudocode shows.
  - **`StaleObjectStateException` never discards:** nothing was written for the stale write (ADR-0010, Decision 4).
  - **In a transaction** (`StatementsInTransaction`, `BatchInTransaction`) nothing discards. The implicit transaction is rolled back, or the user's becomes rollback-only, so the outcome is known.

## Decision 5: semantics

The table lists each case and the test that pins it (Decision 7).

| Case | Behaviour |
|---|---|
| An update by anyone, even one that changes no value (`SET name = name`), made by another transaction between load and write | The row's `xmin` changed, so Torpor's update or delete affects 0 rows and throws `StaleObjectStateException`. This is stricter than a counter, which only Torpor-aware writers move. Pinned with raw SQL from outside the session. |
| A change made by the session's **own** transaction | It is not detected. Within one transaction every row version it writes carries the same id (Context), so an update made earlier in the same transaction (by Torpor or by the session's native SQL) leaves `xmin` equal to what Torpor holds once Torpor wrote the row in that transaction. `xmin` detects other transactions, which is what optimistic concurrency is for. |
| Two sessions racing, READ COMMITTED (PostgreSQL's default) | The loser either loaded before the winner committed (sequential race) or its `UPDATE` waits on the winner's row lock (overlapping race). Either way it affects 0 rows and throws `StaleObjectStateException`; the winner's values stay. |
| REPEATABLE READ or SERIALIZABLE | The loser fails with SQLSTATE 40001 (a `DbException`), not `StaleObjectStateException`. That goes through ADR-0004's failure path, as for a counter version. Documented, not tested. |
| Equality only | The predicate is `=`. Nothing orders versions or computes the next one, so wraparound of 32-bit ids is harmless, except that a row could in theory carry the same id again after 2^32 transactions (accepted). `VACUUM FREEZE` does not change the value read (Context). |
| Insert, then update, in one transaction | The insert returns X (the transaction's id). The update checks `xmin = X`, matches, and returns X again. The in-memory value is X after both. In autocommit (two flushes, two transactions) the update returns the second transaction's id. |
| Insert | `xmin` is excluded and the member's prior value is ignored. After the flush, the member holds the value the insert returned. |
| Delete | It checks `xmin`, returns nothing, and its entry is forgotten. A stale delete throws `StaleObjectStateException`, and the row stays. |
| Delete of an instance the session never loaded (ADR-0007) | It binds the value the instance holds, as a counter does. An instance that never went through a flush holds 0 and its delete is stale. Documented, as for counters. |
| Children under cascade (ADR-0010) | A cascaded insert, update, orphan delete or delete of a generated-version child returns or checks its own `xmin`. A child changed outside the session after the cascade loaded it makes the flush stale, and the implicit transaction rolls the whole flush back. Membership changes do touch the owner's row since ADR-0024: its `xmin` moves through a guard (ADR-0010, Decision 5, superseded). |
| Tenant-scoped entities (ADR-0013) | The predicate order is key, version, tenant. A cross-tenant row affects 0 rows and is stale, as today. `RETURNING` is unaffected. |
| `Get` after a stale failure | ADR-0010, Decision 4 applies unchanged. `Get` returns the same tracked instance with its old `xmin`, its write stays pending, and the next flush throws again. Recovery is a new session, which loads the current `xmin`. |
| A flush accepted inside a user transaction that is then rolled back | The member keeps the id of the rolled-back transaction, the row keeps the old one, and the next write of that entity is stale. A counter behaves the same way (`old + 1` in memory). Documented, not tested. |
| Native SQL that hydrates the entity | It must select `xmin` explicitly (`SELECT t.*, t.xmin FROM …`), because `SELECT *` does not return system columns. Otherwise the existing missing-column error is raised (`EntityColumnResolver.Resolve`). When the missing column is the shape's generated version (`shape.IsVersionGenerated` and the missing name equals `shape.ColumnAt(shape.VersionOrdinal)`; no new shape member), that error gains one database-neutral sentence: `'{column}' is the entity's generated version; a database may not return it from SELECT *, so select it explicitly.` `Torpor.Sql` learns no PostgreSQL name. Torpor matches result columns ignoring case (ADR-0006, Decision 8), so a table that also has a user column `"XMIN"` would make `t.*, t.xmin` ambiguous. That edge is documented, not handled. |
| A read that finds an entity already tracked | The identity map wins, and the in-memory `xmin` is not refreshed, as for every column. |

## Decision 6: diagnostics

| Id | Severity | Meaning |
|---|---|---|
| TORP0038 (changed) | Error | A counter version (no `Generated`, or `Generated(VersionGeneration.Never)`) is not a non-nullable `int` or `long`. Its message gains a hint for `uint`: `for PostgreSQL's xmin, use Version<uint>(…).Column("xmin").Generated(VersionGeneration.Always)`. The `ConvertedBy` branch is removed, because the DSL no longer offers it on a version. |
| **TORP0056** | Error | A generated version (`Generated(VersionGeneration.Always)`) is not a non-nullable `uint`, or its column is not `xmin`. Message: `The generated version '{0}' must be a non-nullable uint mapped to the column "xmin" (PostgreSQL's row version); it is '{1}' on column '{2}'`. |
| **TORP0057** | Error | A PostgreSQL system column (`xmin`, `xmax`, `cmin`, `cmax`, `ctid`, `tableoid`) is mapped by anything other than a generated version, so Torpor would write it. Message: `The column '{0}' of '{1}' is a PostgreSQL system column, which cannot be inserted or updated; map xmin with Version<uint>(…).Column("xmin").Generated(VersionGeneration.Always)`. |
| **TORP0058** | Error | The argument of `Generated` is not a compile-time constant of `VersionGeneration` with a defined value. |

- All are mapping-generator errors in `src/Torpor.Generators/AnalyzerReleases.Unshipped.md` (TORP0038's row is unchanged). Nothing is added to `Torpor.Domain`.
- **At most one diagnostic per `Version` call, in this order of precedence:** TORP0058 (the `Generated` argument), then TORP0056 (a generated version's type or column), then TORP0038 (a counter's type), then TORP0057 (a counter on a system column). For example, `Version<uint>("_v").Column("xmin")` without `Generated` reports only TORP0038, whose hint names the fix, and `Version<int>("_v").Column("xmin").Generated(VersionGeneration.Always)` reports only TORP0056. TORP0057 is reported for a counter version only when it has none of the others. A version reported by any of these is emitted as the plain member it names, as ADR-0010 does for TORP0038, and that plain member is not then reported again by TORP0057. Every other member kind on a system column reports TORP0057.
- **Reading `Generated`.** `MappingReader.AddVersion` reads the `Generated` calls first. When there are two or more, it reports TORP0013 (`RepeatedSetting`, the descriptor `ReportRepeatedSettings` uses) on the second call itself. It then removes every `Generated` call from the modifier list before it calls `AddMember`. The shared `ReadModifiers` would otherwise report `Generated` as an unsupported statement, and would never see it to report the repetition. A `Generated` call on any receiver other than a version cannot compile, because only `VersionMapping<T>` has it.
- **Emission.** `EntityShape.Create` is called with the named argument `versionGenerated: true`, never positionally. The predicate binding is the dedicated `unchecked((int)…)` line of Decision 3. `BindInsert` skips the version's ordinal. `BindUpdate` binds no next value (today's `unchecked(version + 1)` before the key is emitted only for a counter), so its order is: changed columns, key, current version.

## Decision 7: tests the implementation has

Names are binding unless a file's conventions force a different form. Each rule gets a mutation check that reverts it and sees its test fail, with the build asserted to have 0 errors before the run (`tasks/lessons.md`, 2026-12-03 and 2026-12-04).

- **NHibernate reference** (`tests/Torpor.Reference.NHibernate/Versions/GeneratedVersionReference.cs`, table `tickets (id uuid PRIMARY KEY, name text)` created by hand): it commits the probe P3 observations. The insert omits `xmin` and is followed by a `SELECT … xmin`; the update predicate is followed by a `SELECT`; an insert and an update in one transaction keep the same value; a stale update and a stale delete after a raw `UPDATE … SET name = name` throw `StaleObjectStateException`; a `uint` member fails with `PropertyAccessException`.
- **Generator** (`VersionMappingTests`, plus a new `GeneratedVersionMappingTests` if the file grows past what is readable):
  - a field and a property generated version are emitted with no diagnostic;
  - TORP0056 for an `int` with `Always`, for a `uint?`, for a `uint` without `.Column("xmin")`, and for a `uint` on `Column("version")`;
  - TORP0057 for `Field<uint>("_x").Column("xmin")`, for `Property(…).Column("ctid")`, for an `Id` on `"xmin"`, for a counter `Version<int>(…).Column("xmin")`, for a `ManyToOne` on `.Column("tableoid")`, and none for `.Column("XMIN")`;
  - TORP0058 for a non-constant argument and for `(VersionGeneration)7`;
  - TORP0013 for `Generated` called twice;
  - TORP0038 for `Version<uint>` without `Generated`, with the new hint;
  - each invalid case reports exactly the one id the precedence rule gives it (`Version<uint>(…).Column("xmin")` without `Generated` → TORP0038 only).
  - Emitted code: the insert binder skips the version; the update binds `unchecked((int)…)` after the key; `BindVersion` binds `int`; `AdvanceVersion` is empty and `AcceptGeneratedVersion` writes the member; `EntityShape.Create(…, versionGenerated: true)`; `<Entity>Columns` has no version member; `Changes` skips it.
- **Shape and syntax** (`EntityShapeTests`, `EntityStatementSyntaxTests`, `InsertStatementTests`/`UpdateStatementTests` or the file that tests node factories today):
  - `versionGenerated` without a version column throws, and `IsVersionGenerated` is set as expected;
  - golden SQL for every statement of Decision 2, with the version first, in the middle and last, a composite key, and a tenant-scoped shape;
  - the counter and unversioned golden statements unchanged;
  - `RETURNING` copied, empty by default, and a null element or repeated column rejected.
- **Executions and tracker, with hand-written persistences** (`tests/Torpor.Tests/Sessions/Writes/*`, beside `AtomicBatchTests`): `WriteExecutionFactory.For` returns today's instances when `ReadsVersions` is false and the `ReadingVersions` instances when it is true, for every row of its table; `BatchWriteChecks` reads result sets in order and stops at a missing one; `HasAffectedRowChecks` is false for a batch whose only recorded writes return versions.
- **Fake database** (`tests/Torpor.Samples.Tests/Sessions/SessionGeneratedVersionTests.cs`; the fakes need `ExecuteDbDataReader` for writes on `FakeCommand` and a multi-result reader on `FakeBatch`, both scripted by `FakeDatabase`). Sync and async for each:
  - an insert sends no `xmin` and the member takes the returned value only after the flush (not before, and not after a failed flush);
  - an update binds the key and then `int` `unchecked((int)xmin)`, including a value above `int.MaxValue`, and the member takes the returned value;
  - a 0-row update is stale and names the type and identifier, in autocommit, implicit and explicit transactions;
  - a delete checks the version and reads nothing;
  - a batch of [plain insert, generated insert, counter update, generated update, delete] maps each result set to its write, and the counter write still uses `RecordsAffected`;
  - `AtomicBatch` takes an insert-only generated flush in one batch, with no transaction;
  - each missing-version case throws `InvalidOperationException`: no result set, `FieldCount` 0, or no row with `RecordsAffected` 1. In an implicit or explicit transaction the session is not discarded and the writes stay pending. In autocommit (a single write) and in an atomic batch the session is discarded (the next operation throws the discarded-session error);
  - `Get` after a stale failure returns the same instance with the old value;
  - **a counter-versioned and an unversioned flush call `ExecuteNonQuery`, never `ExecuteReader`** (the fakes count each). This is the proof that the counter path is unchanged.
- **PostgreSQL scenarios, JIT and Native AOT** (`tests/Torpor.Npgsql.Scenarios/RowVersions/RowVersionScenarios.cs`, run by both suites as `NpgsqlScenarios` is), on new test entities (`HANDOVER`):
  - two sessions load one row, the first commits an update, and the second's update throws `StaleObjectStateException`;
  - an **overlapping** race: the first session updates in an open explicit transaction, the second's flush is started and blocks, the first commits, and the second throws (with a timeout so a hang fails the test);
  - a row touched by raw SQL (`UPDATE … SET title = title`) between load and write makes the update stale and the delete stale;
  - the in-memory value equals `SELECT xmin` after an insert and after an update;
  - insert and update in one explicit transaction: the update succeeds and the value is the transaction's;
  - a parent and children inserted in one flush outside a transaction (an atomic batch) all receive their values;
  - a cascade delete with a child touched by raw SQL is stale and the whole flush rolls back;
  - a tenant-scoped entity updates and a cross-tenant write is stale;
  - `Get` after a stale failure returns the stale instance, and a new session sees the current value;
  - native SQL with `t.*, t.xmin` hydrates, and `SELECT *` raises the missing-column error with the new sentence.
- **Mutations** (one per rule, at minimum):
  - drop the `xmin` predicate (the racing and raw-SQL scenarios fail);
  - drop `RETURNING` from the update (the "value equals `SELECT xmin`" scenario and the fake missing-version test fail);
  - read result sets without `NextResult` (the mixed-batch fake test fails);
  - bind `uint` instead of `int` (the scenarios fail under JIT and AOT);
  - store the value before acceptance (the failed-flush fake test fails);
  - remove each diagnostic (its generator test fails).
- **The counter path's cost.** A session with no generated-version tracker runs today's execution instances (`ReadsVersions` false). Its only new work is one field read per flush to fill the profile, as the factory test and the `ExecuteNonQuery`-only fake test above prove. A `load-modify-flush` benchmark with `--compare main` (`plans/developer-journey-8020.md` conventions) is run if the sandbox allows it. If not, `docs/benchmarks/0010-generated-version-unmeasured.md` records that it was not run, and why the code shows no change.

## Implementation slices (in order; each one green and pushed)

Order rule: the runtime that reads returned versions (slice 4) lands before the generator emits a working generated version (slice 5). That way no pushed state can run a generated-version entity with a pipeline that ignores `RETURNING`.

1. **`test(reference)`: NHibernate generated version.** Adds the reference tests of Decision 7. It changes no product code.
2. **`feat(mapping)!`: `VersionGeneration`, `VersionMapping<T>`, TORP0056–0058.**
   - DSL types, generator reading and diagnostics with their precedence, the TORP0038 change, and `AnalyzerReleases.Unshipped.md`.
   - Until slice 5, a *valid* generated version is reported as TORP0056 through the same descriptor, whose message is parameterized: its last argument holds the reason, here "generated versions are not implemented yet". A second descriptor with the same id would upset release tracking. So nothing can build an entity with a half-working version, and the build stays green. The generator test that asserts this is replaced in slice 5.
   - Tests: the generator diagnostics of Decision 7.
3. **`feat(sql)!`: generated version in the shape, statements and dialect.**
   - `EntityShape` overload and `IsVersionGenerated`, `Returning` on `InsertStatement` and `UpdateStatement`, `PostgreSqlDialect`, `EntityStatementSyntax`.
   - Tests: shape, syntax, golden SQL and node factories.
4. **`feat(sessions)!`: read the returned version in the write pipeline.**
   - `IEntityPersistence.AcceptGeneratedVersion` is added. The generator emits it with an empty body for every entity.
   - Every hand-written implementer gets an empty body: `tests/Torpor.Samples.Tests/Sessions/Fakes/HookedOrderPersistence.cs`, `tests/Torpor.Samples.Tests/Contract/PersistenceContract.cs`, `tests/Torpor.Tests/Sessions/Fakes/Widgets.cs`, and the persistences in `tests/Torpor.Tests/Sessions/{CollectionEdgesTests,TenantOpeningTests,FlushRanksTests,EntityTrackerLoadTests,MappingCatalogTests,TenantCatalogGuardsTests}.cs` (every file that implements `AdvanceVersion` today; `grep -rl AdvanceVersion tests`).
   - `FlushProfile.ReadsVersions`, the tracker registry's `HasGeneratedVersions`, `ReturnsVersion`, `VerifyReturnedVersion` and the pending slots, `AcceptWrites`, `BatchWriteChecks`, the `ReadingVersions` instances of the four executions, `WriteExecutionFactory.For`, `AutocommitOutcome.DiscardApplied`, and the native-SQL message.
   - Fakes: extend `tests/Torpor.Tests/Sessions/Fakes/ScriptedReader.cs` with several result sets (`NextResult`) and a scripted `RecordsAffected` (it returns `false` and `-1` today), and `ScriptedBatch.cs` with `ExecuteDbDataReader`.
   - Tests: the executions and tracker tests of Decision 7, with a hand-written generated-version persistence in `tests/Torpor.Tests/Sessions/Fakes`.
5. **`feat(mapping)!`: emit the generated version.**
   - Remove slice 2's temporary error. Emit the shape call, `BindInsert` without the version, the `int4` predicate binding, the empty `AdvanceVersion`, `AcceptGeneratedVersion`, and the `<Entity>Columns` exclusion.
   - Add the test domain (`HANDOVER`), the fake readers on writes and the fake-database tests of Decision 7.
   - Tests: emitted-code assertions and compile tests, and `SessionGeneratedVersionTests`.
6. **`test(npgsql)`: generated-version scenarios** under JIT and Native AOT (`scripts/test-npgsql-aot.sh`). Tables are added to `ScenarioSchema`.
7. **`feat(samples)`: the sample's `Customer` maps `xmin`** (`private uint _rowVersion`, `public uint RowVersion`). The walkthrough renames a customer and checks the row version moved. Existing customer fixtures that return rows add an `xmin` column. No DDL change: that is the point.
8. **`docs`:**
   - ADR-0016 status set to implemented, with any deviation found;
   - the benchmark note of Decision 7;
   - no edit of `plans/`, which the step's task does not ask for. The header pointers in ADR-0004, ADR-0006 and ADR-0010 are already in place (Step 1).

## Amendments from the implementation

Found while implementing (Step 2), with the evidence. Nothing else of Decisions 1 to 7 changed.

1. **A cascaded delete with a touched child fails with PostgreSQL's foreign-key error, not `StaleObjectStateException`** (amends the *Children under cascade* row of Decision 5).
   - **Observed:** scenario `ACascadedDeleteWithAChildTouchedByRawSqlRollsBackAndDeletesNothing`. The stale `DELETE` of the child affects 0 rows and leaves it in place, so the parent's `DELETE` in the same batch hits `cards_board_id_fkey` (SQLSTATE 23503). The server raises that before Torpor reads any row count, because it reads them after the batch.
   - **Still true:** the implicit transaction rolls the whole flush back and nothing is deleted. Where the database does not stop first, the child's stale write is `StaleObjectStateException`: scenario `AnOrphanChildTouchedByRawSqlMakesTheFlushStaleAndRollsItBack` (an orphan delete of a touched child, with the parent's update rolled back).
   - **Reasoned, not tested:** the same holds for a counter version (ADR-0010), because it is a property of one batch with a foreign key, not of `xmin`.
2. **`uint?` is not a TORP0056 case.** `Version<TVersion>` has `where TVersion : struct`, so `Version<uint?>` cannot be written. A `uint?` field mapped with `Version<uint>` is the existing field-type mismatch that the generated `Verify()` reports at startup (`MappingVerificationWriter`). The Decision 7 test for `uint?` was dropped. Not tested here.
3. **The execution tests use a stub tracker, not a hand-written persistence** (amends the *Executions and tracker* bullet of Decision 7). `VersionReadingTests` drives the four executions with a tracker whose checks are scripted. The tracker's own behaviour (`VerifyReturnedVersion`, the pending slots, `AcceptWrites`) is tested through the generated persistence in `SessionGeneratedVersionTests`, including the mutation "store the value before acceptance".
4. **The discard after a missing version excludes the stale exception, in `AutocommitStatement` and `AtomicBatch`:** `StaleObjectStateException` derives from `InvalidOperationException`, so the `catch` that discards the session after a missing version has the filter `when (failure is not StaleObjectStateException)`. Neither can throw it from `VerifyReturnedVersion`, which is why the filter is a guard and not a behaviour.
5. **The mappings of the test domain live once**, in `tests/Torpor.Npgsql.Scenarios/RowVersions/RowVersionMappings.cs`, and the Samples test project compiles that file by link. The scenario catalog of a tenant-scoped type needs a tenant to open a session, so `TenantNote` has a factory of its own.
6. **TORP0056's temporary parameter** (slice 2) was removed in slice 5: the message is the one of Decision 6.
7. **The Customer of the sample** (slice 7) maps `xmin`. Its fake fixtures carry the column and script a returned version for every flushed insert or update. `SessionVersioningTests.AnUnversionedEntityThatAffectsNoRowStaysSilent` used the customer as its unversioned entity, so it uses the `Page` of the test assembly now.
8. **The pending version slots are emptied, and a missing one is an error** (amends the *pending slots* paragraph of Decision 4, which said that nothing clears them). The slots are `uint?`. `AcceptWrites` takes a value and empties its slot, and `RejectWrites` empties the slot of every write it returns to pending. Before it settles any entry, `AcceptWrites` checks that every insert and update of the type has its slot, and throws `InvalidOperationException` ("did not read versions") if one does not, so an execution that skips `VerifyReturnedVersion` is a reported defect and never a silent old value. The check is per entity type: trackers that already accepted keep their entries (the commit has happened by then), so a defect of this kind is reported, not recovered. It cannot occur through the executions of this ADR. Tests: `GeneratedVersionTrackerTests`, with a mutation for each emptying and for the check.
9. **Renumbered at integration.** This branch was cut at `5213274` and first numbered this ADR 0015, its diagnostics TORP0045-0047 and its benchmark note 0009. `origin/main` gained ADR-0015 (`0015-dto-projection-runtime-shape.md`) and TORP0045-0055 (native SQL DTO projections) in the meantime, and 0009 is reserved for the developer-journey audit note, so at the merge this ADR became ADR-0016, the diagnostics TORP0056-0058 and the note `docs/benchmarks/0010-generated-version-unmeasured.md`. Commit messages before the merge still say ADR-0015 and TORP0045-0047.

## Deviations from NHibernate

| Topic | NHibernate 5.7.1 | Torpor |
|---|---|---|
| Reading the generated value back | one `SELECT … xmin` per inserted or updated entity, also in autocommit (**observed**) | `RETURNING "xmin"` on the write; zero extra round trips (Decision 4) |
| Member type for `xmin` | `int` (a `uint` cannot be mapped, **observed**) | `uint` only (TORP0056) |
| Predicate parameter | `int4` (**observed**: `DbType.Int32` from an `int` member) | `int4` from `unchecked((int)uint)` (same wire type, full range) |
| When the member is set | during the flush, right after the re-read (**observed**) | after the whole flush succeeds (ADR-0010, Decision 2) |
| Insert column list | `xmin` omitted, with or without `insert="false"` (**observed**) | the same |
| Stale update or delete | `StaleObjectStateException` (**observed**) | the same |
| Generated version column | any column, any version type | `xmin` only (Open question 1) |

## Open questions

1. **Other database-generated versions** (a trigger-maintained `bigint` or `timestamptz`). Recommended: only when a model needs one. It would lift TORP0056's column rule, bind the version by its own type, and keep `RETURNING`.
2. **Detecting changes made by the session's own transaction.** `xmin` cannot do it (Decision 5). Recommended: document only, since optimistic concurrency guards against other transactions.
3. **TORP0057 is a PostgreSQL rule in a dialect-free generator.** It refuses `xmin`, `xmax`, `cmin`, `cmax`, `ctid` and `tableoid` for every mapping. Torpor targets PostgreSQL only (`plans/developer-journey-8020.md`), so the consequence is accepted. If a second dialect is ever added, the rule must move behind the dialect: a generator option, or a check at session-factory build.
4. **Refreshing a tracked entity's `xmin` on a re-read** (NHibernate's `Refresh`) belongs with ADR-0010's Open question 5.
5. **One policy for the kind of version, and one home for PostgreSQL's rules in the generator.** The kind of version (none, counter, generated) is a `bool` in about fifteen places (`EntityStatementSyntax`, the four executions, the emitter). The generator holds PostgreSQL's rules in three places: the column `xmin`, the list of system columns (TORP0057) and the `int4` binding of the predicate. A second kind of version, or a second dialect (questions 1 and 3), would change all of them. Recommended when one is asked for: a version policy decided once per shape (insert columns, assignments, `RETURNING`, predicate binding) and a single generator type for the PostgreSQL rules. Not done: the ADR chose not to abstract for a kind nobody has asked for.
6. **The pending version slots belong with the entry table.** `EntityTracker` keeps them in a `uint?[]` beside `EntityEntryTable`, which owns the other per-entry arrays. Recommended: move them there if the tracker grows another per-entry slot.
