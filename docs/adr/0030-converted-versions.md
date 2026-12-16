# ADR-0030: Converted and nullable versions, and `uint` as a provider type

- **Status:** Implemented. Decisions 1 and 2 (#91, #92) merged on `main` in #114 (`fefaae7`);
  Decisions 3 to 7 (#90) implemented on branch `feat/converted-versions`.
- **Date:** 2026-12-11 (updated 2026-12-16)
- **Issues:** #90 (a value-object row version), #91 (`uint` and `uint?` as provider scalars). #92
  (`EntityRefresh.Version` and a same-member native write) is decided in
  [ADR-0023](0023-session-context-and-repositories.md), Amendment 2, note 1, and only touches this
  ADR where a refresh reads a converted version (Decision 5).
- **Authority.**
  - Owner decisions of **2026-12-11**:
    - **#90:** `Version<T>` accepts a converter, and a nullable version means "not persisted yet":
      Torpor fills it after the `INSERT` (the generated `xmin`) or gives it the initial counter.
    - **#91:** `uint` and `uint?` join the core provider set (ADR-0006, Decision 4), and the tests
      that used `uint?` as the "unsupported type" example move to another type.
    - **#91, schema validation:** a `uint` member is accepted on an `xid` column only (open
      question 6, answered "só xid"), and `uint` binds as `xid` (open question 3).
    - **#92:** keep the behaviour and document it (ADR-0023).
  - Owner decisions of **2026-12-16** (#90):
    - **Open question 1:** a null counter inserts with the seed `1`.
    - **Open question 2:** the lifted form takes three type arguments,
      `ConvertedBy<TConverter, TDomain, TProvider>()`, in `NullableColumnConversion`, as on fields;
      no C# 14 extension block.
    - **Open question 4:** a converted version's domain is a struct only (nullable or not).
    - **Open question 5:** a nullable version without a converter (`int?`, `long?`, `uint?`) is
      allowed with the same meaning of null.
- **Amends:**
  - [ADR-0016](0016-database-generated-version.md): Decision 1 (`VersionMapping<T>` gains
    `ConvertedBy`, and `Version<T>` loses `where T : struct`), Decision 6 (TORP0056 and TORP0038
    accept the nullable and converted forms) and Amendment 2 (`Version<uint?>` can now be written).
    This partly revokes the removal of converters on versions.
  - [ADR-0010](0010-optimistic-concurrency.md): a counter may be nullable or converted, and a null
    counter is inserted with the seed `1` (Decision 4).
  - [ADR-0006](0006-query-runtime-contract.md): Decision 4 (the core's nullable set gains `uint?`)
    and Decision 5 (the provider list gains `uint`).
  - [ADR-0004](0004-dialect-binding-and-runtime-contract.md), Slice 4: the Npgsql binder types a
    `uint` as `xid` (Decision 2).
  - [ADR-0029](0029-schema-validation.md), Decision 5: `uint` is accepted on an `xid` column only.
  - [ADR-0033](0033-stateless-session.md): `Insert` and `InsertMultiple` call `AcceptInsertedVersion`
    after a successful write (Decision 2 and Decision 4), and generated versions call
    `VerifyGeneratedVersion` before commit or before acceptance.
  - `IEntityPersistence` gains `static abstract` members `AcceptInsertedVersion` and
    `VerifyGeneratedVersion`, implemented by generated and hand-written persistence types.
- **Evidence:** the code at `3f5fe01` (`origin/main`): `src/Torpor/Mapping/{ClassMapping,
  VersionMapping,NullableColumnConversion}.cs`, `src/Torpor/Conversion/{ProviderTypes,
  CoreNullableConversions,ValueConversions}.cs`, `src/Torpor/Sessions/IEntityPersistence.cs`,
  `src/Torpor/Sessions/Tracking/EntityTracker.cs` (`AcceptWrites`, `AcceptIncrement`, `Materialize`,
  the locked-row check), `src/Torpor/Sql/Schema/PostgreSqlTypes.cs`,
  `src/Torpor.Npgsql/Binding/{NpgsqlParameterBinder,NullParameterTypes}.cs`,
  `src/Torpor.Generators/Mapping/Reading/{MappingReader,ProviderTypes}.cs`,
  `src/Torpor.Generators/Mapping/Emission/{PersistenceEmitter,ColumnBinding,ColumnReadExpression}.cs`.
  Probe **P1** (throwaway console app, not committed), run on 2026-12-11 against
  `postgres:18-alpine` with Npgsql 11.0.0, on both `NpgsqlDataSource.Create` and
  `NpgsqlSlimDataSourceBuilder` (with `EnableArrays`). Facts are marked **observed** (P1) or
  **reasoned**.

## Context

The first user maps PostgreSQL's `xmin` (ADR-0016) and wants the domain to see it as a value
object, `RowVersion? Version`, a `readonly record struct RowVersion(uint Value)` where `null` means
"not persisted yet". Today only a private non-nullable `uint` works: `Version<TVersion>` has
`where TVersion : struct`, which `uint?` and `RowVersion?` do not satisfy, `VersionMapping<T>` has no
`ConvertedBy` (ADR-0016, Decision 1), and TORP0056 refuses any generated version that is not a
non-nullable `uint`. The same user reads `INSERT … RETURNING xmin` as `uint?`, which throws
`NotSupportedException`, because `uint?` is outside the core's nullable set (ADR-0006, Decision 4),
although Torpor itself reads `xmin` as `uint`.

Facts that shape the design:

- **Npgsql 11 binds no bare `uint`.** An `NpgsqlParameter<uint>` without `NpgsqlDbType` or
  `DataTypeName` throws `InvalidCastException` (**observed**, as ADR-0016 observed it), and so does
  an `NpgsqlParameter<uint[]>`. With a type name (**observed**):

  | Parameter typed as | `xmin = $1` | `oid_col = $1` | `bigint_col = $1` | `UPDATE … SET bigint_col = $1` | `SELECT $1` |
  |---|---|---|---|---|---|
  | `oid` | `operator does not exist: xid = oid` | works | works | works | `uint` |
  | `xid` | works | `operator does not exist: oid = xid` | `operator does not exist: bigint = xid` | `column "b" is of type bigint but expression is of type xid` | `uint` |
  | `int8` (`long`) | `operator does not exist: xid = bigint` | works | works | works | `long` |
  | `int4` holding the bits (`unchecked((int)v)`) | works | works (`-1` matches `4294967295`) | compares the negative value | stores the negative value | `int` |

  Every failure in the first three rows is an error; the `int4` row is silently wrong against
  `bigint` for values above `int.MaxValue`. No cast reaches `xid` from `oid` or `bigint`; a cast
  through text does (`$1::text::oid`, `xmin::text::bigint`, **observed**).
- **Arrays of `uint` bind as `xid[]`.** `uint[]`, `List<uint>` and `uint?[]` with
  `DataTypeName = "xid[]"` match `xmin = ANY($1)` (**observed**).
- **Reading.** `INSERT … RETURNING xmin` returns a `System.UInt32`; `GetFieldValue<uint?>` reads
  it; `NULL::xid` is `IsDBNull` with field type `UInt32`; a `bigint` column cannot be read as `uint`
  (`Reading as 'System.UInt32' is not supported for fields having DataTypeName 'bigint'`)
  (**observed**).
- **Every read, write and comparison of a version is a generated persistence member.** The runtime
  holds a generated version as `uint` between a write and its acceptance (the tracker's pending
  slots, `IncrementOutcome`), and otherwise asks the persistence: `Hydrate`, `Refresh`
  (`EntityRefresh.Full`), `RefreshVersion` (`EntityRefresh.Version`), `MatchesRowVersion` (a locked
  read of a tracked entity, ADR-0020), `Capture` (ADR-0025's snapshot, whose version is never
  compared), `BindInsert`, `BindUpdate` (the checked update, the owner's version-only update of
  ADR-0024 and `LockMode.Force` of ADR-0020), `BindVersion` (the `DELETE` predicate and the locked
  select of a tracked entity), `AdvanceVersion` (an accepted counter update, a guard, `Force`) and
  `AcceptGeneratedVersion` (an accepted generated write, `Force`). So a converter can be applied in
  generated code alone; the runtime never sees the domain type (**reasoned** from the code).
- **A nullable field already has a converter form.** `Field<OrderId?>` names the converter of
  `OrderId` through the lifted `NullableColumnConversion.ConvertedBy<TConverter, TDomain, TProvider>()`;
  the instance form on a nullable field is TORP0021. The C# constraint
  `TConverter : IValueConverter<TVersion, TProvider>` cannot name the underlying type of a
  `Nullable<TVersion>` (**reasoned**, as for fields).
- **Schema validation compares nullability both ways** (ADR-0029, Decision 2): a nullable member on a
  `NOT NULL` column is a `ColumnRejectsNull` mismatch.
- **Torpor does not use the version to tell a new entity from a persisted one.** The session's state
  does (`Add`/`Persist` versus a load, ADR-0022), so `null` is the domain's signal, which Torpor can
  keep true but never reads to decide anything (**reasoned** from `EntityTracker`).

## Decision 1: `uint` and `uint?` are provider types (#91, owner)

- `Torpor.Conversion.ProviderTypes` (and the generator's copy, kept equal by a test) gains `uint`:
  19 types. Its collection list gains `IEnumerable<uint>` and `IEnumerable<uint?>`, which a test
  keeps in step with the types. The core's nullable set (`CoreNullableConversions`) gains `uint?`:
  17 types.
- What that changes, with no other code: a `Field<uint>`/`Property` maps without a converter;
  `UniqueResult<uint>`, `UniqueResult<uint?>`, `List<uint?>`, a DTO member of `uint` or `uint?`, a
  `[Sql]` method that returns `uint?`, and an unconstrained-`T` hole of `uint?` work; a converter or
  a JSON document whose domain is `uint`, `uint[]` or a collection of `uint` is refused as a
  provider type when it is registered for a whole factory (ADR-0027's value-bound refusal).
- The tests that used `uint?` as the type outside the set now use `ushort?`, which stays outside it.

## Decision 2: the Npgsql binder types a `uint` as `xid` (default)

- `NpgsqlParameterBinder.Add<uint>` binds an `NpgsqlParameter<uint>` with `DataTypeName = "xid"`;
  `AddNull<uint>` binds a NULL of `NpgsqlDbType.Xid`; `Add<T>` of `uint[]`, `uint?[]`, `List<uint>`
  and `List<uint?>`, and `AddArray<uint>`, bind with `DataTypeName = "xid[]"`. Another type that only
  implements `IEnumerable<uint>` is not typed, and Npgsql refuses it.
- **Why `xid`.** In Torpor a `uint` is the row version, `xmin` (ADR-0016), and the first user compares
  it in native SQL (`WHERE xmin = {version}`). Every other use fails loudly with PostgreSQL's
  operator or column-type error, never silently, and a cast through text reaches `oid`
  (`{value}::text::oid`). **Rejected:** `oid`, Npgsql's natural reading type, because `xid = oid`
  does not exist and no cast reaches `xid`; `int8`, for the same reason; the `int4` bits that the
  generated version predicate uses, because they are silently wrong against `bigint` and come back
  from `SELECT {value}` as a negative `int`.
- The rule lives in the Npgsql binder. The core stays free of PostgreSQL types, and a generated
  version keeps its `int4` predicate (ADR-0016, Decision 3), which never goes through `Add<uint>`.
- **Schema validation follows the binding** (amends ADR-0029, Decision 5): a `uint` member is
  accepted on an `xid` column only (the generated `xmin`, or a user column of type `xid`). An `oid`
  or `cid` column reads as `uint` but refuses the `xid` that Torpor writes (**observed** for `oid`).
  **This narrowed what `main` did:** the validation shipped with #110
  (`PostgreSqlTypes`, `[typeof(uint)] = ["xid", "oid", "cid"]`) accepted all three. Before `uint`
  became a provider type, a `uint` member was only a version (ADR-0016), normally `xmin`, so the
  narrowing rejects a `uint` version mapped to an `oid` or `cid` column (a breaking change); for any
  other `uint` member it turns into a validation error a mapping that would otherwise fail at its
  first write.
  The alternative, keeping `oid` and `cid`, needs the binder to write those columns another way
  (open question 6).

## Decision 3: the mapping DSL of a converted or nullable version (#90)

```csharp
// xmin as a value object; null until the first flush that inserts it
Version<RowVersion?>("_version")
    .Column("xmin")
    .Generated(VersionGeneration.Always)
    .ConvertedBy<RowVersionConverter, RowVersion, uint>();

// a counter as a value object, never null
Version<Revision>("_revision").ConvertedBy<RevisionConverter, long>();

// nullable without a converter
Version<uint?>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
Version<int?>("_version");
```

- **`Version<TVersion>` (both overloads) and `VersionMapping<TVersion>` drop
  `where TVersion : struct`.** The generator decides which types a version takes (Decision 6).
  Removing a constraint breaks no caller.
- **`VersionMapping<TVersion>.ConvertedBy<TConverter, TProvider>()`** for a non-nullable version,
  where `TConverter : IValueConverter<TVersion, TProvider>`, like `ColumnMapping<T>.ConvertedBy`.
- **The lifted form for a nullable version** (owner, 2026-12-16):
  `NullableColumnConversion.ConvertedBy<TConverter, TDomain, TProvider>(this VersionMapping<TDomain?>)`
  with `where TDomain : struct`, the form a nullable field uses. The owner's sketch,
  `ConvertedBy<RowVersionConverter, uint>()` on a `RowVersion?`, cannot be constrained to the
  underlying type in C#: compiling both C# 14 extension-block variants fails — with the instance
  `ConvertedBy` present the compiler raises `CS0311`, and with both forms as extensions it raises
  `CS1061`. Leaving the converter unconstrained to avoid this would defeat compile-time checking. The
  instance form on a nullable version is TORP0021, as on a field.
- The modifiers chain in any order; each one at most once (TORP0013).
- **Which types a version takes** (owner, 2026-12-16):

  | Kind | Without a converter | With a converter |
  |---|---|---|
  | Counter (no `Generated`, or `Never`) | `int`, `long`, `int?`, `long?` | a struct `T` or `T?` whose converter stores `int` or `long` |
  | Generated (`Always`, column `xmin`) | `uint`, `uint?` | a struct `T` or `T?` whose converter stores `uint` |

  **A converted version's domain is a struct** (owner, 2026-12-16): the owner's case, and a value
  type's equality is its value's (a class would compare by reference unless it overrides `Equals`,
  and a locked read compares versions). **A nullable version without a converter** (`uint?`, `int?`,
  `long?`) is allowed (owner, 2026-12-16): the meaning of null is the same whether or not a
  converter is named.
- The converter's domain registers in `AddTo` like any converter's (`AddStructConversion`), so
  `RowVersion` and `RowVersion?` bind in `[Sql]` holes and read as scalars and DTO members. A counter
  version, converted or not, is in `<Entity>Columns` with its domain type, like a converted field; a
  generated version stays out of it (ADR-0016, Decision 3).

## Decision 4: what a nullable version means (owner: null means "not persisted yet")

Torpor never stores NULL in a version column.

| Case | Behaviour |
|---|---|
| Insert, generated version | Unchanged: the column is not inserted, and after the flush is accepted the member holds the returned value, through the converter. |
| Insert, counter, member null | The `INSERT` writes the seed **`1`** (owner, 2026-12-16; NHibernate's seed for a null `unsaved-value`), and after the flush is accepted the member holds the seed, through the converter. Before acceptance nothing reaches the entity, so a failed flush leaves it null. |
| Insert, counter, member set | Unchanged (ADR-0010): the `INSERT` writes the member's value. |
| Update, delete, `LockMode.Force`, the owner's version-only update, with the member null | The predicate binds a NULL of the provider type (and the counter's next value is NULL too), which matches no row: `StaleObjectStateException`, as for an instance that never went through a flush (ADR-0016, Decision 5; ADR-0007). |
| A locked read of a tracked entity whose version is null | Its version does not match the row's: stale, as for any other mismatch (ADR-0020). |
| A row whose counter column is NULL | Hydrates null (and every write of it is then stale). The column should be `NOT NULL`; schema validation says so (below). |
| Schema validation | The version's `ColumnDefinition` is non-nullable whatever its member, so a `NOT NULL` column is expected. |

A **non-nullable** converted version keeps the meaning a non-nullable `int` or `uint` has today: a
generated version ignores the member until the first insert returns a value, and a counter inserts
its member's value (`default(Revision)` through the converter).

## Decision 5: where the converter applies

Every path of the Context's list goes through the converter, in the generated code:

| Generated member | A converted and/or nullable version |
|---|---|
| `Hydrate`, `Refresh` (`EntityRefresh.Full`), `RefreshVersion` (`EntityRefresh.Version`) | The provider value is read and converted; NULL is null for a nullable member. |
| `MatchesRowVersion` | Compares in the stored provider type: `!reader.IsDBNull(ordinal) && ToProvider(member) == value`, the same criterion as `WHERE` (zero boxing for structs without `IEquatable<T>` and value-based for structs holding reference fields such as `byte[]`); a null member never matches. |
| `Capture` | The snapshot keeps the member, never compared (`Changes` skips the version). |
| `BindInsert` | A counter binds `ToProvider(member)`, or validates `FromProvider(seed)` and binds the seed for a null member; a generated version is skipped. |
| `BindUpdate`, `BindVersion` | A counter's next value is `ToProvider(member) + 1` in the provider type, validated with `FromProvider(nextValue)` before binding when converted, and its current value is `ToProvider(member)`; a generated version binds `int4` holding the bits of `ToProvider(member)`. A null member binds the NULL of that type. |
| `AdvanceVersion` | A converted counter becomes `FromProvider(ToProvider(member) + 1)`; a null member stays null. An unconverted one is incremented as today (`int?` with the lifted `++`). |
| `AcceptGeneratedVersion` | The member becomes `FromProvider(version)`. |
| **`AcceptInsertedVersion`** (new) | Called on every accepted insert of a counter-versioned entity: preserves a non-null version and assigns `FromProvider(seed)` when a nullable counter is null; empty for non-nullable counters, generated versions and unversioned entities. |
| **`VerifyGeneratedVersion`** (new) | Validates `FromProvider(version)` before a write commits (or right after execution in autocommit); empty for unconverted, counter and unversioned entities. |

- **`IEntityPersistence.AcceptInsertedVersion(TEntity entity)`** and
  **`IEntityPersistence.VerifyGeneratedVersion(uint version)`** are `static abstract` members, like
  `AdvanceVersion` and `AcceptGeneratedVersion`, so an omitted implementation fails at compile time.
  `EntityTracker.AcceptWrites` calls `AcceptInsertedVersion` for each accepted `Inserting` entry of
  a counter-versioned type (a cached flag, like `_isVersionGenerated`), before the snapshot;
  `EntityTracker.VerifyReturnedVersion` calls `VerifyGeneratedVersion` before storing the returned
  version. An unversioned or unconverted entity pays nothing for validation (JIT-inlined empty
  bodies) and one flag test per accepted insert.
- **Converter failure safety (Decision 5 rule):** a value converter throwing in `BindInsert` (seed)
  or `BindUpdate` (next counter) sends no SQL for that command (and sends nothing for the whole
  flush when every write shares one batch or fails on the first statement); when multiple writes run
  without batching (`WriteBatching.None`), earlier statements already executed inside the flush's
  implicit or user transaction and are rolled back / mark the transaction rollback-only before any
  entry is accepted. A generated-version converter throwing in `VerifyGeneratedVersion` inside an
  implicit or explicit transaction rolls back / marks the transaction rollback-only before commit; in
  an autocommit single statement or `AtomicBatch` (where the write already committed),
  `AutocommitOutcome.FailAppliedVersion` always discards the session first (even on
  `StaleObjectStateException` or `OutOfMemoryException`), wraps converter errors in
  `InvalidOperationException`, and leaves `OutOfMemoryException` and missing-version errors
  (`NoReturnedVersionException`) unwrapped. `IValueConverter` documents that `ToProvider` and
  `FromProvider` must be deterministic and side-effect-free; if a converter still throws during
  `Session.AcceptWrites`, the session always transitions to `Faulted` (`Discard()` + `FailFlush()`,
  marking an active user transaction rollback-only) without leaving half-accepted entries.
- **Nothing else in the runtime changes.** The pending slots and `IncrementOutcome` keep the `uint`
  the database returned; `LockMode.Force`, the owner guard of ADR-0024, the refresh of ADR-0023 and
  the locked read of ADR-0020 reach the member only through the members above.

## Decision 6: diagnostics

At most one version diagnostic per `Version` call, in this order: TORP0058 (the `Generated`
argument), **TORP0123**, **TORP0122**, TORP0056, TORP0038, then TORP0057 for a counter. The
converter's own diagnostics (TORP0021 for the instance form on a nullable version, TORP0025 for a
nullable provider, an inaccessible type) come from the shared modifier reading, as for a field. A
version reported by any of them is mapped as the plain member it names, as ADR-0016 does.

| Id | Severity | Meaning |
|---|---|---|
| **TORP0122** (new) | Error | A converted version's converter stores a type its kind does not take: a counter's stores `int` or `long`, a generated version's `uint`. Message: `The version '{0}' is stored as '{1}' by its converter; a counter version's converter stores int or long, and a generated version's (Generated(VersionGeneration.Always)) stores uint`. |
| **TORP0123** (new) | Error | A converted version's type is not a struct or its `Nullable<T>`. Message: `The version '{0}' is a '{1}'; a converted version is a struct, nullable or not, such as a readonly record struct over the stored value`. |
| TORP0056 (changed) | Error | A generated version is not a `uint`, a `uint?` or a converted struct, or its column is not `xmin`. Message: `The generated version '{0}' must be a uint, a uint? or a struct converted to uint (ConvertedBy), mapped to the column "xmin" (PostgreSQL's row version); it is '{1}' on column '{2}'`. |
| TORP0038 (changed) | Error | A counter is not an `int`, a `long`, their nullable or a converted struct. Message: `The version '{0}' is a '{1}'; a counter version is an int or a long, nullable or not, or a struct converted to one of them (ConvertedBy), because the session increments it; for PostgreSQL's xmin, use Version<uint>(…).Column("xmin").Generated(VersionGeneration.Always)`. |

TORP0122 and TORP0123 are mapping-generator errors in `src/Torpor.Generators/AnalyzerReleases.Unshipped.md`.

## Decision 7: tests

- **Core:** the provider list and collection parity tests at 19 types; the nullable set with `uint?`;
  a `uint?` scalar read, bind and unconstrained hole; the moved "outside the set" tests on `ushort?`.
- **Npgsql binder** (`NpgsqlParameterBinderTests` and the integration test that compares each
  typed NULL with the type of a non-null value): `uint` binds `xid`, its NULL `xid`, `uint[]` and
  `List<uint>` `xid[]`.
- **Generator:** each form of Decision 3 emits with no diagnostic (field and property, converted and
  nullable, counter and generated); TORP0122, TORP0123, the changed TORP0056 and TORP0038 cases,
  TORP0021 for the instance form on a nullable version, and the precedence; the emitted code of
  `BindInsert` (seed), `BindUpdate` (next and current in provider space), the generated predicate
  (`int4` of the converted value), `AdvanceVersion`, `AcceptGeneratedVersion`,
  `AcceptInsertedVersion`, and a non-nullable `ColumnDefinition`.
- **Fake database** (`tests/Torpor.Samples.Tests`), sync and async: a null generated version is
  filled only after an accepted flush; a null counter inserts `1` and holds it after acceptance, and
  stays null after a failed flush; an update binds the converted value; a null version's delete is
  stale.
- **PostgreSQL scenarios, JIT and Native AOT,** for a `RowVersion?` over `xmin` and over a counter:
  an insert fills it; an update checks it and advances it; a stale write throws
  `StaleObjectStateException`; `LockMode.Force` advances it; `EntityRefresh.Version` and `Full` take
  the row's value; and `INSERT … RETURNING xmin` read as `uint?` (the first user's statement), a
  `uint` hole compared with `xmin`, a `uint?` NULL hole, a DTO member of `uint?`.

## Deviations from NHibernate

| Topic | NHibernate 5.7.1 | Torpor |
|---|---|---|
| A custom version type | `IUserVersionType` (seed, next, compare) | a value converter over `int`, `long` or `uint`; Torpor computes the next value in the provider type |
| An unsaved version | `unsaved-value` (`undefined`, `null`, `negative` or a value) decides if an entity is new | the session's state decides; `null` is only the domain's signal, which Torpor fills |
| Seed of a null counter | `1` | `1` |
| `uint` parameters | not mappable (ADR-0016) | bound as `xid` |

## Open for the owner

1. **The seed of a null counter is `1`** (NHibernate). `0` would match ADR-0010's "the member's
   current value, `0` by default". *Decided by the owner (2026-12-16): `1`.*
2. **The lifted form takes three type arguments** (`ConvertedBy<RowVersionConverter, RowVersion,
   uint>()`), as on a nullable field. Both C# 14 extension-block variants for the two-argument
   sketch fail to compile (`CS0311` with the instance `ConvertedBy` present; `CS1061` with both
   forms as extensions), and leaving the converter unconstrained is rejected. *Decided by the owner
   (2026-12-16): three type arguments in `NullableColumnConversion`, no extension block.*
3. **`uint` binds as `xid`** (Decision 2); `oid` is the alternative. *Decided with #91 (#114,
   2026-12-11): `xid`.*
4. **A converted version's domain must be a struct**; a class could be allowed if versions were
   compared in the provider type. *Decided by the owner (2026-12-16): struct only.*
5. **A nullable version without a converter** (`uint?`, `int?`, `long?`) is allowed with the same
   meaning of null; the owner asked only for the converted form. *Decided by the owner (2026-12-16):
   allowed.*
6. **Schema validation accepts `uint` on `xid` only** (was `xid`, `oid`, `cid`). *Decided by the
   owner (2026-12-11): `xid` only; shipped in #114.*
