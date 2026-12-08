# ADR-0021: Enum mappings: integer, text and native PostgreSQL enum

- **Status:** Proposed (awaiting the owner on the open questions; the recommended defaults are implementable).
- **Date:** 2026-12-08
- **Amends** [ADR-0002](0002-mapping-dsl.md) (the column DSL gains enum storage), [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (`IParameterBinder` and `ParameterSink` gain a database-typed binding) and [ADR-0011](0011-criteria-queries.md) (an enum column's criteria values bind through its storage) and [ADR-0006](0006-query-runtime-contract.md) (Decision 5: value conversions gain an enum registration keyed by storage). `IParameterBinder` gains required members: the commits are marked `!`.
- **Why now:** the owner (2026-12-08): "Enums, assim como no NH, podem ir como inteiro, texto ou enumeração nativa (acho que no NH isso não existe, mas seria interessante)." The first user stores enums as `text` holding the C# member name exactly (PascalCase), `[Flags]` enums as `int`, and uses no native PostgreSQL enum.
- **Evidence:** the code at `4b13012`: `src/Torpor/Mapping/{ColumnMapping,ComponentMapping}.cs`, `src/Torpor/Conversion/{IValueConverter,ValueConversions,AmbiguousConversion}.cs`, `src/Torpor/Sql/Binding/{IParameterBinder,ParameterSink}.cs`, `src/Torpor.Npgsql/Binding/NpgsqlParameterBinder.cs`, `src/Torpor.Generators/Mapping/Reading/MappingReader.cs` (`RequireUnboxedComparison`), `src/Torpor.Generators/Mapping/{EntityMap,Emission/ColumnReadExpression}.cs`, `src/Torpor.Generators/Projections/Emission/ProjectionEmitter.cs`, `src/Torpor/Sessions/Queries/Criteria/Column.cs`, `samples/Ordering/Ordering.Persistence/Orders/OrderStatusConverter.cs`. NHibernate 5.7.1 and Npgsql 11.0.0 were **observed** with throwaway probes (not committed) in `tests/Torpor.Reference.NHibernate` against `postgres:18-alpine`; one micro-measurement (a `Stopwatch` loop, JIT, .NET 11.0.0, 20 million calls, three rounds, not a BenchmarkDotNet run). Facts are marked **observed**, **measured**, **documented** or **reasoned**.

## Context

### Torpor today

- **An enum member with no converter is accepted by the generator** (it is a value type the dirty-check comparer handles without boxing, `RequireUnboxedComparison` exempts `TypeKind.Enum`), read with `reader.GetFieldValue<TEnum>(ordinal)` (no typed getter) and bound as `NpgsqlParameter<TEnum>` by `NpgsqlParameterBinder.Add<T>`. A DTO projection reads it through `ValueConversions.Read<TEnum>`, which falls back to `GetFieldValue<TEnum>` when nothing registered the type.
- **Npgsql refuses both directions (observed, E2)**, on `NpgsqlDataSource.Create`, on a slim data source and on a slim one with `EnableUnmappedTypes()` alike: writing `NpgsqlParameter<Color>` into an `int4` or a `text` column, or with `$1::int4`, throws `InvalidCastException: Writing values of type 'Color' is not supported for parameters having no NpgsqlDbType or DataTypeName`; `GetFieldValue<Color>` throws `InvalidCastException: Reading as 'Color' is not supported for fields having DataTypeName 'integer'` (`'text'` for a text column). So an enum member mapped today builds, passes `Verify()`, and fails at its first write or read.
- **The working way today is a hand-written converter**, `ConvertedBy<OrderStatusConverter, string>()` with two `switch` expressions (the sample).

### NHibernate (observed, D)

| Mapping | Column type from `SchemaExport` | NH type | Parameter on insert and in `Restrictions.Eq` |
|---|---|---|---|
| plain enum (default) | `integer` | `EnumType<T>` | `Int32` `1` |
| `Type<EnumStringType<T>>()` | `character varying(255)` | `EnumStringType<T>` | `String` `Closed` |
| `[Flags]` with `EnumStringType<T>` | `character varying` | `EnumStringType<T>` | `String`: `A \| B` stored as `A, B` |
| `byte`-backed enum (default) | `smallint` | `EnumType<T>` | `Byte` |
| nullable enum (default) | `integer` | `EnumType<T>` | `Int32`; `null` stored as NULL |

- Reading back: `99` in the default column gives `(Status)99`, **silently**; `'Nope'` in an `EnumStringType` column throws `HibernateException` "Can't Parse Nope as Status" (inner `ArgumentException` "Requested value 'Nope' was not found."); a flags column holding `'3'` parses to `A, B`; `''` throws. `EnumCharType<T>` also exists.
- NHibernate has no native-enum type (the owner's remark).

### Npgsql and a native PostgreSQL enum without `MapEnum` (observed, E)

`CREATE TYPE probe_mood AS ENUM ('Happy', 'Sad')`; the three data sources (default, slim, slim with `EnableUnmappedTypes()`) behaved identically; the slim builder also exposes `MapEnum`/`UnmapEnum`.

| Operation | Result |
|---|---|
| `INSERT … VALUES ($1)`, `NpgsqlParameter<string>` | `42804`: column "mood" is of type probe_mood but expression is of type text |
| same with `$1::probe_mood` | works |
| same with `DataTypeName = "probe_mood"` on the parameter | works (slim included) |
| same with `NpgsqlDbType.Unknown` (generic and non-generic) | works |
| `UPDATE … SET mood = $1` | untyped text `42804`; `Unknown` works |
| `WHERE mood = $1`, text parameter | `42883`: operator does not exist: probe_mood = text; works with the cast, `Unknown` or `DataTypeName` |
| an invalid label `'Nope'` | `22P02`: invalid input value for enum probe_mood: "Nope" |
| reading the column: `GetString`, `GetFieldValue<string>`, `GetValue` | the string `"Happy"`, no cast, no mapping |

So a native enum can be written as a string parameter that names its database type and read as a string, with no `MapEnum<T>()` registration (whose Native AOT behaviour was **not verified**).

### Names at compile time (measured)

On the micro-measurement above (five members): `Enum.ToString()` 8.4–11.6 ns and **24 B allocated** per call; a generated `switch` returning literals 2.5–3.0 ns, 0 B. `Enum.Parse<T>` 9.8–14.0 ns; a generated `switch` on the string 3.1–9.1 ns (first round warm-up), 0 B. Rough numbers, but the direction is clear and the generated form needs no enum metadata at run time.

## Decision 1: the mapping DSL

```csharp
Field<OrderStatus>("_status");                                 // integer: NHibernate's default
Field<OrderStatus>("_status").AsInteger();                     // the same, stated
Field<OrderStatus>("_status").AsString();                      // text, the member's name: NHibernate's EnumStringType
Field<OrderStatus?>("_previousStatus").AsString();             // nullable: NULL <-> null
Field<OrderStatus>("_status").AsNativeEnum("order_status");     // a PostgreSQL CREATE TYPE … AS ENUM
Field<Permissions>("_permissions");                            // [Flags]: integer only
```

- **Three extension methods in `Torpor.Mapping`** (`EnumColumnMapping`), each with two overloads, for `ColumnMapping<TEnum>` and `ColumnMapping<TEnum?>` where `TEnum : struct, Enum`: `AsInteger()`, `AsString()`, `AsNativeEnum(string typeName)`. Extensions, so they appear only on enum columns and the compiler rejects them elsewhere. They work wherever a `ColumnMapping` is returned: `Field`, `Property`, and the same inside `Component` (`ComponentMapping.Field`/`Property`). Like every DSL member they throw `MappingIsCompiled` when run: the generator reads them.
- **Names.** `AsString` is NHibernate's `EnumStringType` (the "String" of its name, and `string` is the provider type); `AsInteger` its default `EnumType`; `AsNativeEnum` has no NHibernate counterpart: "native" is the owner's word and the type is the database's own enum type; the argument is the database type name, a compile-time constant (TORP0002), non-empty (TORP0019), unquoted, optionally schema-qualified (`"billing.order_status"`).
- **Nothing declared means integer** (NHibernate's default, kept): Open question 1 holds the alternative of requiring a choice.
- **Not combinable** with `ConvertedBy` (a converter is the other way to say how a value is stored) or with another storage method: **TORP0066**. A hand-written converter remains valid for anything else (lower-case names, legacy codes).
- **No naming policy now**: the stored name is exactly the C# member name (the first user's requirement, and NHibernate's `EnumStringType`, observed `Closed`). A policy (`snake_case`, or a per-member name attribute) is Open question 2.

## Decision 2: what is generated, and the four places enum storage is not just a converter

The storage is **modelled as `MappedColumn.EnumStorage`** in the generator (kind: integer, string or native; the enum's fully qualified name; the provider type; for native, the database type name), not disguised as a `ColumnConversion`. It reuses the converter path where that path fits (the `IValueConverter<TEnum, TProvider>` shape, nullable lifting, dirty checking) and adds enum-specific emission in exactly four places, listed so the implementation cannot miss one (found by the architecture review):

1. **The generated type.** One class per enum type and storage used in the mapping assembly, `internal`, implementing `IValueConverter<TEnum, TProvider>`, named and filed by the enum's **fully qualified name, sanitised** (`Ordering_Domain_Orders_OrderStatus_AsString`, file `Ordering.Domain.Orders.OrderStatus.AsString.g.cs`), so two `Status` enums of two namespaces never collide.
   - `AsString`/`AsNativeEnum`: `TProvider = string`. `ToProvider` is `value switch { OrderStatus.Draft => "Draft", … }`; `FromProvider` is `text switch { "Draft" => OrderStatus.Draft, … }` (ordinal, case-sensitive). No `Enum.ToString`, `Enum.Parse` or `Enum.GetNames` (measured above).
   - `AsInteger` (and the default): `TProvider` is the integer of the underlying type (table below), `ToProvider` a cast, `FromProvider` a cast after a **defined-value check**: a `switch` over the declared values for a plain enum; `(value & ~AllDeclaredBits) == 0` for a `[Flags]` enum.
   - A third, **static, non-interface** member `FromProviderOrThrow(TProvider value, string column, string table)` that throws Decision 4's message. `IValueConverter<,>` gains nothing (hand-written converters are untouched).
2. **Hydration.** For a column with `EnumStorage`, `ColumnReadExpression` emits a call to the concrete generated type, `Generated.FromProviderOrThrow(reader.GetString(ordinal), "status", "orders")` (an expression, so it fits the current emitter), instead of the `FromProvider<TConverter, TDomain, TProvider>` helper.
3. **Binding.** `ColumnBinding` (insert, update) and the criteria bind delegate of `ColumnsEmitter` emit `sink.Add<TProvider>(Generated.ToProvider(value))` for integer and string, and `sink.AddWithDatabaseType(Generated.ToProvider(value), "order_status")` / `AddNullWithDatabaseType("order_status")` for native. `MappedColumn.DatabaseType` is the only discriminator.
4. **Criteria descriptor type.** `ProviderIsText` is **false** for every enum storage, so `ColumnsEmitter` emits `Column<Order, OrderStatus>`, never `TextColumn` (which would offer `Like(string)`, failing on a native enum with `enum ~~ text`).

**Registration (`AddTo`, for DTO projections and native SQL holes).** The enum is registered by **(enum, storage, database type) identity**, not by converter type: a new registration kind, `GeneratedEnumConversion`, whose `IsSameRegistrationAs` compares those three values. Two mapping assemblies of one factory that map `OrderStatus` with the same storage therefore make one claim, though each has its own `internal` generated type; two different storages (or a storage in one mapping and a hand-written `ConvertedBy` in another, the integer default included, since it is a storage) are two claims and keep today's `AmbiguousConversion` failure at the read or bind, which a runtime test pins. **For a native enum the entry binds with its database type** (`ValueConversions.Bind`/`BindNullable` call `AddWithDatabaseType`), so a native SQL hole (`$"… where mood = {Mood.Happy}"`, through `SqlQuery.Bind`) binds correctly.

| Underlying type | Provider type | PostgreSQL column |
|---|---|---|
| `byte`, `sbyte`, `short` | `short` | `smallint` (NHibernate observed `smallint` for `byte`) |
| `ushort`, `int` | `int` | `integer` |
| `uint`, `long` | `long` | `bigint` |
| `ulong` | none: **TORP0067** | |

- **The native enum's database type travels with the parameter, not in the SQL.** New **required** members `IParameterBinder.AddWithDatabaseType(DbParameterCollection parameters, string value, string databaseType)` and `AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType)` (non-generic: the only value is a `string`), forwarded by `ParameterSink`. Required, like ADR-0017's `AddArray`, so an implementer finds the gap at compile time rather than at the first native write (default members throwing `NotSupportedException` were considered and rejected for that reason). `NpgsqlParameterBinder` adds `new NpgsqlParameter<string> { TypedValue = value, DataTypeName = databaseType }` (observed to work for INSERT, UPDATE and WHERE on every data source kind). `KeyCollector`, the internal binder of batch keys, throws its single-column message (an enum is never an identifier, TORP0022). The test binders change with it: `FakeBinder`, `FailingBinder`, both `RecordingBinder`s, `NoopBinder`, `RecordingNpgsqlBinder`. The core carries only a provider-neutral type name; what "native enum" means (casting, label order, quoting) is the provider's job, as `NullParameterType` is. Chosen over:
  - **a cast in the SQL** (`$1::order_status`): a cast node in the public AST and per-column type information in every statement builder, criteria included;
  - **`NpgsqlDbType.Unknown`** (also observed to work): the server infers the type from context, which fails where there is none (`$1 IS NULL`) and accepts a wrong mapping silently;
  - **`MapEnum<T>()` on the data source**: a registration the application must keep in step with the mappings, Npgsql's own name translation, and unverified under Native AOT.
- **Not verified:** a schema-qualified (`billing.order_status`) or mixed-case (`"OrderStatus"`) `DataTypeName`; only an unqualified lower-case type was probed. Slice 1 probes both before TORP0011's rule for the name is frozen; if either fails, `AsNativeEnum` accepts only what works.
- **Restriction:** `In(...)` binds one parameter per value (ADR-0011). If it ever moves to `AddArray`/`InArrayPredicate`, a native enum needs the array type (`order_status[]`).
- **Reading a native enum** is reading a string (`GetString`; observed with no mapping).

## Decision 3: `[Flags]`, nullable, components, duplicates

- **`[Flags]` enums are integer only.** `AsString` or `AsNativeEnum` on a `[Flags]` enum is **TORP0064**. NHibernate stores `"A, B"` (observed), a format no other reader of the table expects, and a native enum holds one label.
- **Nullable enums** (`TEnum?`): NULL ↔ `null` through the existing nullable conversion; a non-nullable enum member reading NULL throws today's "Column … is NULL but … is not nullable".
- **Enums inside components**: the same methods and rules; the generated type is shared with entity columns of the same enum and storage.
- **Two members with the same value** (`Active = 1, Enabled = 1`) under `AsString`/`AsNativeEnum`: `ToProvider` cannot choose a name: **TORP0065**. Under integer storage they are one value, accepted.
- **Identifiers**: an enum is not an accepted identifier type (TORP0022 unchanged).

## Decision 4: an unknown value read from the database

- **Every storage throws; none returns an undeclared value.** Entity hydration: `InvalidOperationException` generated inline, as the NULL-column error is: "Column status of orders holds 'Nope', which is not a member of Ordering.Domain.Orders.OrderStatus" (integer: "holds 7"; flags: "holds 12, which has bits OrderFlags does not declare"). DTO projections and other callers of `FromProvider`: `InvalidOperationException` naming the enum and the value.
- **Deviation for integers:** NHibernate returns `(Status)99` silently (observed). An undeclared value means the database holds something the code does not know; carrying it into the domain makes every `switch` over the enum take a branch nobody wrote. A database that legitimately runs ahead of the code (a value added before the deployment) is Open question 3.
- A native enum cannot hold an undeclared label in the database, but it can hold one the C# enum lacks (a label added by a migration): the same error.

## Decision 5: queries and projections

- **Criteria** (`OrderColumns.Status`, typed `Column<Order, OrderStatus>`): `Eq(OrderStatus.Placed)` binds through the column's generated bind delegate: `'Placed'` for `AsString`, `'Placed'` with `DataTypeName = 'order_status'` for `AsNativeEnum`, `1` for integer (NHibernate binds the same values, observed: `Int32 1`, `String Closed`, `Byte 2`). `In(...)` binds one parameter per value (ADR-0011). **Ordering comparisons follow the storage**: `Lt`/`Gt`/`OrderBy` compare names alphabetically for text, the declared label order for a native enum, and numbers for integers; for a `[Flags]` enum the numeric comparison means nothing for flag sets. Documented on the descriptor, which is `Column<TEntity, TEnum>` (no `Like`, Decision 2).
- **DTO projections** (`AliasToBean<T>`) read an enum member through `ValueConversions.Read<TEnum>`, which now finds the enum's registration (Decision 2), so an enum used by any entity mapping is projected with that storage, from any mapping assembly. An enum mapped with two storages in one factory is the existing two-registration case (`AmbiguousConversion`, `InvalidOperationException` at the read). An enum no entity maps falls back to `GetFieldValue<TEnum>` and fails in the driver (observed E2): Open question 4.
- **Native SQL** returning entities (`AddEntity`) hydrates through the same generated reader; an enum value in a native SQL hole binds through the registration (a native enum with its database type, Decision 2).

## Decision 6 (related): members whose type no binder supports

Today the generator reports nothing for a member whose type the provider cannot bind; the failure appears in the driver at the first write or read (observed for enums, E2). This ADR removes the commonest case: no enum reaches the binder raw any more. The general case (a struct value object without `ConvertedBy`, a provider-specific type) is not decided here: the generator does not know which provider a mapping will run on, so the check belongs where both are known. **Recommendation, Open question 5:** a provider declares the CLR types it binds (`DatabaseProvider.Binds(Type)` from a static set, no reflection), each generated shape lists its columns' provider types, and the factory build fails naming every unsupported column.

## Decision 7: diagnostics

Errors, category `Torpor.Mapping`, infrastructure generator. Ids continue after ADR-0019's (TORP0061–0063).

| Id | Rule |
|---|---|
| TORP0064 | `AsString` or `AsNativeEnum` on a `[Flags]` enum |
| TORP0065 | `AsString` or `AsNativeEnum` on an enum with two members of the same value |
| TORP0066 | Enum storage combined with `ConvertedBy`, or two different storage methods on one column (the same method twice stays TORP0013) |
| TORP0067 | Integer storage of a `ulong`-backed enum (no PostgreSQL integer holds it) |

TORP0002 (constant name), TORP0019 (empty name) and TORP0011 (invalid name, extended to the native type name: an identifier, optionally `schema.identifier`) apply to `AsNativeEnum`'s argument.

## Decision 8: implementation slices, in order, with their tests

Each test first and seen failing; mutation checks per `tasks/lessons.md`.

1. **Binding (`feat(sql)!`).** First a throwaway probe of `DataTypeName` with a schema-qualified and a mixed-case type name (Decision 2). `IParameterBinder.AddWithDatabaseType`/`AddNullWithDatabaseType`, `ParameterSink` forwarding, `NpgsqlParameterBinder` (the parameter's type, value and `DataTypeName` asserted), `KeyCollector` throws, the six test binders updated. PostgreSQL scenario (shared set, JIT and AOT): a raw command bound this way writes and filters a native enum column on a slim data source.
2. **Generator (`feat(mapping)!`).** The extension methods; `MappedColumn.EnumStorage`/`DatabaseType`; the generated types (golden source for each storage, an `int`, a `byte` and a `long` enum, a nullable member, a component member, two `Status` enums of two namespaces in one assembly); the four emission points of Decision 2 (golden: the hydration call to `FromProviderOrThrow`; the native binding with `AddWithDatabaseType` in insert, update and the criteria delegate; the descriptor `Column<Order, OrderStatus>`, not `TextColumn`, for a string and a native storage); the `GeneratedEnumConversion` registration; the inline unknown-value errors; TORP0064–0067 and the extended TORP0011, one test each; a mapping with no storage call emits the integer type; emitted code compiles; incremental caching unchanged.
3. **Runtime tests (fake database).** Insert, update and `Eq`/`In` bind `"Draft"`/`1`/typed native strings; hydration of each storage; an unknown text, an undeclared integer and undeclared flag bits throw naming column and value; nullable round trip; a projection reads an enum registered by a mapping; two mapping assemblies with the same storage of one enum register one claim and project; two storages (or a storage and a `ConvertedBy`) make the projection fail with the ambiguity message.
4. **PostgreSQL scenarios, JIT and Native AOT.** A table with `status text`, `kind smallint`, `flags int`, `mood <native enum type>` in a schema-qualified table; round trip of each; criteria `Eq` and `In` (several values) on each; a native SQL hole binding a native enum value; a native enum type in a non-`public` schema (`billing.mood`) if slice 1's probe allowed it; a `'Nope'` row read throws the named error; a native label missing from the C# enum throws; a `[Flags]` combination round-trips. AOT: 0 IL warnings.
5. **Sample and docs.** `OrderStatusConverter` is replaced by `.AsString()` only if the stored names stay the same (the sample stores `draft`/`placed`, lower case, so it keeps its converter until Open question 2 decides a naming policy); XML docs; spec paragraph; README status line.
   Mutations: (1) drop the defined-value check → the undeclared-integer test fails; (2) bind a native enum without `DataTypeName` → the PostgreSQL native scenario fails with `42804`; (3) let `ProviderIsText` be true for an enum storage → the descriptor golden test fails; (4) register by converter type instead of storage identity → the two-assembly projection test fails.

## Deviations from NHibernate

| # | NHibernate | Torpor | Why |
|---|---|---|---|
| D1 | `Type<EnumStringType<T>>()` | `.AsString()` (and `.AsInteger()`) | Torpor's DSL has no `Type<>`; the name keeps "String" |
| D2 | No native enum | `.AsNativeEnum("type")` | The owner's request; PostgreSQL has the type |
| D3 | An undeclared integer is returned silently (observed) | Throws, naming column and value | An unknown value in the domain is a hidden bug |
| D4 | `[Flags]` as text stored `"A, B"` (observed) | Refused (TORP0064) | A format nobody else reads |
| D5 | `byte` enum bound as `Byte` into `smallint` (observed) | Bound as `short` | Npgsql's type for `smallint`; same column |
| D6 | Names parsed by `Enum.Parse` at run time | Generated `switch` | No metadata at run time, no allocation (measured) |

## Consequences

- Narrower than "just a converter": four generator emission points and one registration kind are enum-specific (Decision 2); the runtime gains `GeneratedEnumConversion` and the database-typed binding, nothing else.
- An enum member works end to end without a hand-written converter, in every storage, under Native AOT; the first user writes `.AsString()` for its text columns and nothing for its `[Flags]` integers.
- **Breaking:** `IParameterBinder` gains two required members (`KeyCollector` and the test binders change). An enum member mapped today without a converter changes from "fails at the driver" to "integer storage", which is a fix, not a break.
- The hand-written converters of existing mappings keep working.

## Open questions (for the owner)

1. **Require an explicit storage** (a diagnostic when an enum column has neither a storage method nor a converter) instead of NHibernate's integer default. Forgetting `.AsString()` on a text column fails at the first write with `42804`, loudly but late. **Recommendation:** keep the integer default (parity). **Default:** integer.
2. **A naming policy** (`AsString(EnumNaming.SnakeCase)`, or a per-member name). **Recommendation:** add the per-mapping policy when a model needs it (the sample's lower-case names would use it). **Default:** exact member names only.
3. **Tolerating undeclared values** for databases that run ahead of the code. **Recommendation:** no; throw (Decision 4). **Default:** throw.
4. **Projecting an enum that no entity maps** (no registered conversion). **Recommendation:** a projection-side default (integer, like the mapping default), generated by the projection generator. **Default:** not built; it fails in the driver as today, documented.
5. **A factory-build check of unsupported member types** (Decision 6). **Recommendation:** build it as described. **Default:** not built in this ADR.
