# ADR-0021: Enum mappings: integer, text and native PostgreSQL enum

- **Status:** Accepted (2026-12-10: the owner answered the open questions; his answers are recorded under "Owner decisions" and shape the decisions below).
- **Date:** 2026-12-08, amended 2026-12-10
- **Amends** [ADR-0002](0002-mapping-dsl.md) (the column DSL gains enum storage), [ADR-0004](0004-dialect-binding-and-runtime-contract.md) (`IParameterBinder` and `ParameterSink` gain a database-typed binding) and [ADR-0011](0011-criteria-queries.md) (an enum column's criteria values bind through its storage) and [ADR-0006](0006-query-runtime-contract.md) (Decision 5: value conversions gain an enum registration keyed by storage). `IParameterBinder` gains required members, and the catalog and the factory gain registration and DDL members: the commits are marked `!`.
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

## Owner decisions (2026-12-10)

The owner answered the five open questions. What each answer changes:

1. **Explicit storage is not required.** An enum column with no storage method is stored as an integer (NHibernate parity). Decision 1 keeps its default.
2. **The naming policy is configurable, and the default is PascalCase.** `.AsString()` and `.AsNativeEnum()` take a policy: `PascalCase` (default), `SnakeCase`, `KebabCase`, `UpperSnakeCase`, `AsDeclared` and `Custom` (Decision 1b). **Interpretation recorded:** the owner called the exact C# member name "nativo"; this ADR reads it as `AsDeclared`, the member name with no transformation, kept apart from `PascalCase`, which re-splits and re-joins the words (`HTTPError` becomes `HttpError`). The policy also names the labels of a native PostgreSQL enum (Decision 1). Every name is computed by the generator at compile time.
3. **An unknown value is never tolerated, and Torpor provides the database constraint.** Reading an undeclared value throws (Decision 4). Torpor also gives the application the `CHECK` constraint that enforces the accepted values in the stored format, and the `CREATE TYPE` text of a native enum (Decision 9). Torpor runs no DDL and still requires none: the application's migrations read the text from a public API.
4. **Projecting an enum that no entity maps is not built** (default kept). It fails in the driver as today; documented.
5. **The factory-build check of unsupported member types is not built** in this ADR (default kept).

## Decision 1: the mapping DSL

```csharp
Field<OrderStatus>("_status");                                       // integer: NHibernate's default
Field<OrderStatus>("_status").AsInteger();                           // the same, stated
Field<OrderStatus>("_status").AsString();                            // text, PascalCase names: NHibernate's EnumStringType
Field<OrderStatus>("_status").AsString(EnumNaming.SnakeCase);        // order_placed
Field<OrderStatus>("_status").AsString(names => names             // per-member names
    .Name(OrderStatus.Draft, "draft")
    .Name(OrderStatus.Placed, "placed"));
Field<OrderStatus?>("_previousStatus").AsString();                   // nullable: NULL <-> null
Field<OrderStatus>("_status").AsNativeEnum("order_status");          // a PostgreSQL CREATE TYPE ... AS ENUM
Field<OrderStatus>("_status").AsNativeEnum("billing.order_status", EnumNaming.SnakeCase);
Field<Permissions>("_permissions");                                  // [Flags]: integer only
```

- **Three extension methods in `Torpor.Mapping`** (`EnumColumnMapping`), for `ColumnMapping<TEnum>` and `ColumnMapping<TEnum?>` where `TEnum : struct, Enum`: `AsInteger()`; `AsString(EnumNaming naming = EnumNaming.PascalCase)` and `AsString(Action<EnumNames<TEnum>> names)`; `AsNativeEnum(string typeName, EnumNaming naming = EnumNaming.PascalCase)` and `AsNativeEnum(string typeName, Action<EnumNames<TEnum>> names)`. Extensions, so they appear only on enum columns and the compiler rejects them elsewhere. They work wherever a `ColumnMapping` is returned: `Field`, `Property`, and the same inside `Component`. Like every DSL member they throw `MappingIsCompiled` when run: the generator reads them.
- **Names of the methods.** `AsString` is NHibernate's `EnumStringType`; `AsInteger` its default `EnumType`; `AsNativeEnum` has no NHibernate counterpart ("native" is the owner's word). The type name argument is a compile-time constant (TORP0002), non-empty (TORP0019), unquoted, optionally schema-qualified (`"billing.order_status"`); TORP0102 refuses any other shape.
- **Nothing declared means integer** (Owner decision 1).
- **Not combinable** with `ConvertedBy` or with another storage method: **TORP0066**. A hand-written converter remains valid for anything else (legacy codes).
- **The policy argument is read at compile time.** `EnumNaming` is a constant; `names` is a lambda whose body is a chain of `names.Name(member, "text")` calls, each member an enum constant and each text a string constant. The generator reads the syntax of the lambda; a shape it cannot read is **TORP0104**.

## Decision 1b: the stored names

All names are computed by the generator and written into the generated code as string literals. No `Enum.ToString`, no reflection and no string transformation runs at run time.

| Policy | Rule | `OrderPlaced` | `HTTPError` | `Version2` |
|---|---|---|---|---|
| `PascalCase` (default) | the words, each with its first letter upper-case and the rest lower-case, joined | `OrderPlaced` | `HttpError` | `Version2` |
| `SnakeCase` | the words lower-case, joined with `_` | `order_placed` | `http_error` | `version2` |
| `KebabCase` | the words lower-case, joined with `-` | `order-placed` | `http-error` | `version2` |
| `UpperSnakeCase` | the words upper-case, joined with `_` | `ORDER_PLACED` | `HTTP_ERROR` | `VERSION2` |
| `AsDeclared` | the C# member name, unchanged | `OrderPlaced` | `HTTPError` | `Version2` |
| `Custom` | the text given in `names.Name(member, "text")`, unchanged | | | |

**Splitting a member name into words** (all case tests are `char.IsUpper`/`char.IsLower`, and all case changes use the invariant culture):

1. An underscore ends a word and is dropped; repeated, leading and trailing underscores produce no empty word.
2. A word ends before an upper-case letter that follows a lower-case letter or a digit (`orderPlaced` gives `order`, `Placed`; `Version2Beta` gives `Version2`, `Beta`).
3. Inside a run of upper-case letters, a word ends before the last upper-case letter of the run when a lower-case letter follows it (`HTTPError` gives `HTTP`, `Error`; `XMLHttpRequest` gives `XML`, `Http`, `Request`). A run followed by nothing, a digit or an underscore stays whole (`IO`, `UTF8`).
4. A digit belongs to the word before it, so `Version2` is one word and `Http2Error` gives `Http2`, `Error`. A lower-case letter after a digit stays in the word (`V2beta` is one word). Digits after an underscore start a word of their own (`Value_2` gives `Value`, `2`).
5. A name that yields no word (only underscores) cannot be named by a policy: TORP0103.

Policy results that the tests pin: `HTTPError` gives `http_error`; `Version2` gives `version2`; `XMLHttpRequest` gives `xml_http_request`, `XmlHttpRequest` (Pascal); `ORDER_PLACED` gives `order_placed`, `OrderPlaced` (Pascal); `Draft` gives `draft`; `Http2Error` gives `http2_error`; `V2beta` gives `v2beta`; `_Hidden` gives `hidden`.

- **Names must be unique and non-empty.** Two members that map to one name (`FooBar` and `Foo_Bar` under `SnakeCase`) are TORP0103; so is an empty or white-space custom name. A member with the same value as another is TORP0065 (Decision 3), before any naming.
- **`Custom` must name every member, once.** An unnamed member, a member named twice or a member the lambda does not name (a name for a value that is not a member) is TORP0104; a shape the generator cannot read is TORP0104 too.
- **Native labels** are limited to 63 bytes by PostgreSQL: a longer name under `AsNativeEnum` is TORP0105. A text column has no such limit.
- **What is stored is the identity of the storage.** Two columns whose computed names are identical share one generated type and one registration, whatever policy produced them (`AsString()` and `AsString(EnumNaming.AsDeclared)` on a PascalCase enum are the same storage).

## Decision 2: what is generated, and where enum storage is not just a converter

**The model.** In the generator an enum column's conversion is an `EnumConversion` (a `ColumnConversion` variant, the other being `ConverterConversion` for a hand-written `ConvertedBy`) holding an **`EnumStorage`**: an abstract record with one sealed variant per way of storing the enum, `TextEnumStorage`, `IntegerEnumStorage`, `FlagsEnumStorage` and `NativeEnumStorage`. Each variant knows its provider type, its storage key, the converter it writes, how it binds and what it registers, so no emitter asks "which kind is this". The emitters ask the column (`MappedColumn.ReadValue`, `ToProviderValue`, `BindValue`, `BindNull`), which asks its conversion: hydration, insert, update and the criteria bind delegate are one path for hand-written and generated converters alike. The runtime has the same four variants for the DDL (Decision 9).

1. **The generated type.** One class per distinct **storage** used in the mapping assembly, `internal sealed`, implementing `IValueConverter<TEnum, TProvider>`, in a namespace named after the assembly (as the registry's), named by the enum's **fully qualified name, sanitised, the storage kind and the first eight hex digits of a stable hash of the storage key** (`Ordering_Domain_Orders_OrderStatus_AsString_1a2b3c4d`; the file is `Torpor.Enums.<type name>.g.cs`), so two `Status` enums of two namespaces never collide, and one enum stored two ways (two policies) gets two types.
   - The **storage key** is canonical: the kind (`int16`, `int32`, `int64`, `string`, `native`), the native type name, and the stored value of every declared member in declaration order, **with `\`, `,` and `:` escaped in every name**, so no two storages share a key (`{"a,b","c"}` is `string:a\,b,c`, `{"a","b,c"}` is `string:a,b\,c`): `string:Draft,Placed`, `native:order_status:Draft,Placed`, `int32:0,1,2` and, for a flags enum, `int32:flags:7`. The key is computed from the names, not from the policy that produced them (Decision 1b), and the type name's hash derives from it.
   - `AsString`/`AsNativeEnum`: `TProvider = string`. `ToProvider` is `value switch { OrderStatus.Draft => "Draft", … }` with the names Decision 1b computed, and **throws for a value that is no member**; `FromProvider` switches on the text (ordinal, case-sensitive). No `Enum.ToString`, `Enum.Parse` or `Enum.GetNames` (measured above).
   - `AsInteger` (and the default): `TProvider` is the integer of the underlying type (table below). **Both directions check the value**: `ToProvider` casts and then refuses a value the enum does not declare, `FromProvider` and `FromProviderOrThrow` refuse it before casting. The check is `value is 0 or 1 or 2` for a plain enum and `(value & ~AllDeclaredBits) == 0` for a `[Flags]` enum. Unknown values are tolerated in neither direction (Owner decision 3).
   - A third, **static, non-interface** member `FromProviderOrThrow(TProvider value, string column, string table)` that throws Decision 4's message. `IValueConverter<,>` gains nothing (hand-written converters are untouched).
2. **Hydration.** `EnumConversion.ReadCall` is `Generated.FromProviderOrThrow(reader.GetString(ordinal), "status", "orders")`, an expression, instead of the `FromProvider<TConverter, TDomain, TProvider>` helper.
3. **Binding.** The emitters write `column.BindValue(column.ToProviderValue(value))`, and `EnumConversion` answers: `sink.Add<TProvider>(Generated.ToProvider(value))` for integer, flags and text, and `sink.AddWithDatabaseType(Generated.ToProvider(value), "order_status")` / `AddNullWithDatabaseType("order_status")` for native; the same path serves insert, update and the criteria bind delegate.
4. **Criteria descriptor type.** `ProviderIsText` is **false** for every enum storage, so `ColumnsEmitter` emits `Column<Order, OrderStatus>`, never `TextColumn` (which would offer `Like(string)`, failing on a native enum with `enum ~~ text`).
5. **An enum with no member** has nothing to store or to accept: it is refused (**TORP0106**) for integer, text and native storage, whose converter and DDL would be empty. A `[Flags]` enum with no member is accepted: it holds only 0.

**Registration (`AddTo`, for DTO projections and native SQL holes).** The enum is registered by **(enum, storage key)**, not by converter type, through two public, generated calls: `MappingCatalog.AddEnumConversion<TEnum, TProvider, TConverter>(string storageKey)` for integer, flags and text, and `MappingCatalog.AddNativeEnumConversion<TEnum, TConverter>(string storageKey, string databaseType)` for native (`TConverter : IValueConverter<TEnum, string>`; a separate method because the entry binds with the database type). They create four internal entry types, `EnumConversion`, `NativeEnumConversion` and the nullable twin of each, whose `ClaimKey` is the storage key: `ValueConversion.IsSameRegistrationAs` compares the key and the type, and falls back to the entry kind for a claim with no key. Two mapping assemblies of one factory that map `OrderStatus` with the same storage therefore make one claim, though each has its own `internal` generated type (the first registered serves reads and binds; both are equivalent by their key); two different storages (or a storage in one mapping and a hand-written `ConvertedBy` in another, the integer default included, since it is a storage) are two claims and keep today's `AmbiguousConversion` failure at the read or bind. Both are pinned: the same-storage case by a test over two real mapping assemblies with generated `AddTo` (`Torpor.Testing.Appointments` and `Torpor.Testing.Visits`), the ambiguous case by a runtime test with claims of different keys. **For a native enum the entry binds with its database type** (`ValueConversions.Bind`/`BindNullable` call `AddWithDatabaseType`), so a native SQL hole (`$"… where mood = {Mood.Happy}"`, through `SqlQuery.Bind`) binds correctly. Mapped columns may store one enum several ways in one factory; it is using such an enum as a parameter, scalar or DTO member that is ambiguous, which the DSL documentation says.

| Underlying type | Provider type | PostgreSQL column |
|---|---|---|
| `byte`, `sbyte`, `short` | `short` | `smallint` (NHibernate observed `smallint` for `byte`) |
| `ushort`, `int` | `int` | `integer` |
| `uint`, `long` | `long` | `bigint` |
| `ulong` | none: **TORP0067** | |

- **The native enum's database type travels with the parameter, not in the SQL.** New **required** members `IParameterBinder.AddWithDatabaseType(DbParameterCollection parameters, string value, string databaseType)` and `AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType)` (non-generic: the only value is a `string`), forwarded by `ParameterSink`. Required, like ADR-0017's `AddArray`, so an implementer finds the gap at compile time rather than at the first native write (default members throwing `NotSupportedException` were considered and rejected for that reason). `NpgsqlParameterBinder` adds `new NpgsqlParameter<string> { TypedValue = value, DataTypeName = databaseType }` (observed to work for INSERT, UPDATE and WHERE on every data source kind). `KeyCollector`, the internal binder of batch keys, throws its own message for a database-typed value ("a database-typed value, such as an enum, is never a key"; an enum is never an identifier, TORP0022). The test binders change with it: `FakeBinder`, `FailingBinder`, both `RecordingBinder`s, `NoopBinder`, `RecordingNpgsqlBinder`. The core carries only a provider-neutral type name; what "native enum" means (casting, label order, quoting) is the provider's job, as `NullParameterType` is. Chosen over:
  - **a cast in the SQL** (`$1::order_status`): a cast node in the public AST and per-column type information in every statement builder, criteria included;
  - **`NpgsqlDbType.Unknown`** (also observed to work): the server infers the type from context, which fails where there is none (`$1 IS NULL`) and accepts a wrong mapping silently;
  - **`MapEnum<T>()` on the data source**: a registration the application must keep in step with the mappings, Npgsql's own name translation, and unverified under Native AOT.
- **`DataTypeName` forms (observed 2026-12-10, Npgsql 11.0.0, slim data source, PostgreSQL 18).** The unquoted name, exact case, optionally schema-qualified, works for INSERT and WHERE: `mood` (on the search path), `probe_s.mood`, `public.low_pub`, `MixedPub` and `probe_s.OrderStatus` (a type created as `"OrderStatus"`). A **quoted** name (`"MixedPub"`, `probe_s."OrderStatus"`) fails with `NotSupportedException: The data type name ... could not be found in the types that were loaded by Npgsql`. So the argument of `AsNativeEnum` is exactly the unquoted form, which is also what the DSL already requires, and the dialect quotes it only when Torpor writes DDL (Decision 9).
- **A type must exist when the data source first connects.** Npgsql loads the database's types on its first connection; a type created later is unknown to it and the same `NotSupportedException` follows, until a new data source is built (or the application calls `ReloadTypes`). This is a fact of the driver, not of Torpor: a migration that creates the type runs before the application's data source opens. Documented on `AsNativeEnum`.
- **Restriction:** `In(...)` binds one parameter per value (ADR-0011). If it ever moves to `AddArray`/`InArrayPredicate`, a native enum needs the array type (`order_status[]`).
- **Reading a native enum** is reading a string (`GetString`; observed with no mapping).

## Decision 3: `[Flags]`, nullable, components, duplicates

- **`[Flags]` enums are integer only.** `AsString` or `AsNativeEnum` on a `[Flags]` enum is **TORP0064** (so the first user's `[Flags]` columns need no call at all). NHibernate stores `"A, B"` (observed), a format no other reader of the table expects, and a native enum holds one label.
- **Nullable enums** (`TEnum?`): NULL ↔ `null` through the existing nullable conversion; a non-nullable enum member reading NULL throws today's "Column … is NULL but … is not nullable".
- **Enums inside components**: the same methods and rules; the generated type is shared with entity columns of the same enum and storage.
- **Two members with the same value** (`Active = 1, Enabled = 1`) under `AsString`/`AsNativeEnum`: `ToProvider` cannot choose a name: **TORP0065**. Under integer storage they are one value, accepted.
- **Identifiers**: an enum is not an accepted identifier type (TORP0022 unchanged).

## Decision 4: an unknown value read from the database

- **Every storage throws; none returns an undeclared value.** Entity hydration: `InvalidOperationException` generated inline, as the NULL-column error is: "Column status of orders holds 'Nope', which is not a member of Ordering.Domain.Orders.OrderStatus" (integer: "holds 7"; flags: "holds 12, which has bits OrderFlags does not declare"). DTO projections and other callers of `FromProvider`: `InvalidOperationException` naming the enum and the value.
- **Deviation for integers:** NHibernate returns `(Status)99` silently (observed). An undeclared value means the database holds something the code does not know; carrying it into the domain makes every `switch` over the enum take a branch nobody wrote. A database that legitimately runs ahead of the code (a value added before the deployment) is not tolerated either (Owner decision 3): the constraint of Decision 9 keeps the database inside the values the code declares, and a deployment adds the member to the code before it adds the value to the data.
- A native enum cannot hold an undeclared label in the database, but it can hold one the C# enum lacks (a label added by a migration): the same error.
- **Why a throw is enough, and where the constraint comes in.** The read is the last line of defence; the `CHECK` constraint (Decision 9) stops the bad value at the write, whoever the writer is. The two use the same list of values, both generated from the same enum.

## Decision 5: queries and projections

- **Criteria** (`OrderColumns.Status`, typed `Column<Order, OrderStatus>`): `Eq(OrderStatus.Placed)` binds through the column's generated bind delegate: `'Placed'` for `AsString`, `'Placed'` with `DataTypeName = 'order_status'` for `AsNativeEnum`, `1` for integer (NHibernate binds the same values, observed: `Int32 1`, `String Closed`, `Byte 2`). `In(...)` binds one parameter per value (ADR-0011). **Ordering comparisons follow the storage**: `Lt`/`Gt`/`OrderBy` compare names alphabetically for text, the declared label order for a native enum, and numbers for integers; for a `[Flags]` enum the numeric comparison means nothing for flag sets. Documented on the descriptor, which is `Column<TEntity, TEnum>` (no `Like`, Decision 2).
- **DTO projections** (`AliasToBean<T>`) read an enum member through `ValueConversions.Read<TEnum>`, which now finds the enum's registration (Decision 2), so an enum used by any entity mapping is projected with that storage, from any mapping assembly. An enum mapped with two storages in one factory is the existing two-registration case (`AmbiguousConversion`, `InvalidOperationException` at the read). An enum no entity maps falls back to `GetFieldValue<TEnum>` and fails in the driver (observed E2): not built (Owner decision 4); the XML documentation of `AliasToBean` and the specification say so.
- **Native SQL** returning entities (`AddEntity`) hydrates through the same generated reader; an enum value in a native SQL hole binds through the registration (a native enum with its database type, Decision 2).

## Decision 6 (related): members whose type no binder supports

Today the generator reports nothing for a member whose type the provider cannot bind; the failure appears in the driver at the first write or read (observed for enums, E2). This ADR removes the commonest case: no enum reaches the binder raw any more. The general case (a struct value object without `ConvertedBy`, a provider-specific type) is not decided here: the generator does not know which provider a mapping will run on, so the check belongs where both are known. **Not built (Owner decision 5).** The design stays here for a later ADR: a provider declares the CLR types it binds (`DatabaseProvider.Binds(Type)` from a static set, no reflection), each generated shape lists its columns' provider types, and the factory build fails naming every unsupported column.

## Decision 7: diagnostics

Errors, category `Torpor.Mapping`, infrastructure generator. TORP0064–TORP0067 were reserved for this ADR by ADR-0019 to ADR-0022; TORP0068–TORP0071 belong to ADR-0022 and TORP0072–TORP0101 are taken by the session contexts and other rules, so the rules after 0067 take **TORP0102 onwards**.

| Id | Rule |
|---|---|
| TORP0064 | `AsString` or `AsNativeEnum` on a `[Flags]` enum |
| TORP0065 | `AsString` or `AsNativeEnum` on an enum with two members of the same value |
| TORP0066 | Enum storage combined with `ConvertedBy`, or two different storage methods on one column (the same method twice stays TORP0013) |
| TORP0067 | Integer storage of a `ulong`-backed enum (no PostgreSQL integer holds it) |
| TORP0102 | The native type name is not an identifier, or `schema.identifier` (no quotes, white space, empty part or more than one dot), or a part is longer than 63 UTF-8 bytes |
| TORP0103 | A naming policy gives a member no name, or two members one name; or a custom name is empty or white space, or repeated |
| TORP0104 | `Custom` names are incomplete (a member without a name, or named twice) or the lambda is not a chain of `names.Name(constantMember, "constant")` calls |
| TORP0105 | A native enum label is longer than 63 bytes |
| TORP0106 | An enum with no members stored as an integer, text or native enum (a flags enum may have none) |
| TORP0107 | The naming policy argument is a constant that is no value of `EnumNaming` (a non-constant one stays TORP0002) |

TORP0002 (constant name) and TORP0019 (empty name) apply to `AsNativeEnum`'s type name. The earlier draft of this ADR extended TORP0011; that rule is the `Mapping` suffix of a mapping class name and does not fit, so the native type name is its own rule.

## Decision 8: implementation slices, in order, with their tests

Each test first and seen failing; mutation checks per `tasks/lessons.md`.

1. **Binding (`feat(sql)!`).** `IParameterBinder.AddWithDatabaseType`/`AddNullWithDatabaseType`, `ParameterSink` forwarding, `NpgsqlParameterBinder` (the parameter's type, value and `DataTypeName` asserted), `KeyCollector` throws, the test binders updated. PostgreSQL scenario (shared set, JIT and AOT): a raw command bound this way writes and filters a native enum column on a slim data source, in a schema-qualified type and a mixed-case type (the probe of Decision 2).
2. **Runtime registration and DDL (`feat(conversion)!`).** `EnumConversion` and its nullable twin, `MappingCatalog.AddEnumConversion`, the registration identity (same key one claim; a different key, or a `ConvertedBy`, `AmbiguousConversion`); a native enum's entry binds with its database type; `EnumNaming`, `EnumNames<TEnum>` and the DSL extensions (compile-only); the four `EnumColumnDefinition` variants, `MappingCatalog.AddEnumColumn`, the DDL nodes and `EnumDdlScript` (Decision 9). Unit tests on a fake binder and a fake reader.
3. **Generator (`feat(mapping)!`).** `EnumConversion` and the four `EnumStorage` variants; the naming algorithm (Decision 1b), tested in isolation with every row of its table; the generated types (golden source for each storage, an `int`, a `byte` and a `long` enum, a nullable member, a component member, two `Status` enums of two namespaces in one assembly, one enum stored two ways); the four emission points of Decision 2 (golden: the hydration call to `FromProviderOrThrow`; the native binding with `AddWithDatabaseType` in insert, update and the criteria delegate; the descriptor `Column<Order, OrderStatus>`, not `TextColumn`, for a string and a native storage); the `AddEnumConversion` and `AddEnumColumn` registrations; the inline unknown-value errors; TORP0064–0067 and TORP0102–0107, one test each; a mapping with no storage call emits the integer type; emitted code compiles; incremental caching unchanged; a refused input still compiles the rest.
4. **Runtime tests (fake database, `test(mapping)`).** Insert, update and `Eq`/`In` bind `"Draft"`/`1`/typed native strings; hydration of each storage; an unknown text, an undeclared integer and undeclared flag bits throw naming column and value; nullable round trip; a projection reads an enum registered by a mapping; two mapping assemblies with the same storage of one enum register one claim and project; two storages (or a storage and a `ConvertedBy`) make the projection fail with the ambiguity message.
5. **PostgreSQL scenarios, JIT and Native AOT.** A table with `status text`, `kind smallint`, `flags int`, `mood <native enum type>` in a schema-qualified table; round trip of each; criteria `Eq` and `In` (several values) on each; a native SQL hole binding a native enum value; a native enum type in a non-`public` schema; a `'Nope'` row read throws the named error; a native label missing from the C# enum throws; a `[Flags]` combination round-trips; **the emitted DDL is applied to the scenario's tables, an out-of-range insert by plain SQL fails with `23514`, and a valid one succeeds** (text, integer, flags, native). AOT: 0 IL warnings.
6. **Sample and docs.** The sample's `OrderStatusConverter` (lower-case names, `draft`/`placed`) is replaced by `.AsString(EnumNaming.SnakeCase)`, with the stored values unchanged; XML docs; spec paragraph; README status line.

Mutations: (1) drop the defined-value check → the undeclared-integer test fails; (2) bind a native enum without `DataTypeName` → the PostgreSQL native scenario fails with `42804`; (3) let `ProviderIsText` be true for an enum storage → the descriptor golden test fails; (4) register by converter type instead of storage key → the two-assembly projection test fails; (5) stop splitting an acronym (`HTTPError` as one word) → the naming test fails; (6) drop the flags mask from the constraint → the flags DDL scenario accepts an out-of-range value and fails.

## Decision 9: the database constraint (Owner decision 3)

**Torpor still runs no DDL and requires none.** It gives the application the text; the application's migration tool (or a hand-written migration) runs it, or ignores it. Reading an undeclared value throws either way (Decision 4).

**What is emitted, per enum column, in the stored format:**

| Storage | Statement |
|---|---|
| `AsString` | `ALTER TABLE "schema"."orders" ADD CONSTRAINT "orders_status_enum_check" CHECK ("status" IN ('Draft', 'Placed'))` |
| integer (a plain enum) | `... CHECK ("kind" IN (0, 1, 2))`: the distinct declared values, ascending |
| integer (`[Flags]`) | `... CHECK (("flags" & ~7) = 0)`: the bitwise OR of every declared value is the mask |
| `AsNativeEnum` | no constraint: the type enforces it. The statement is the type: `CREATE TYPE "billing"."order_status" AS ENUM ('Draft', 'Placed')` |

- **NULL.** A nullable enum column is not made `NOT NULL`: a `CHECK` passes on NULL, so the constraint is the same for `TEnum` and `TEnum?`. NOT NULL is the table's business.
- **Quoting.** Identifiers (schema, table, column, constraint, type) are quoted by the dialect through the writer; string values are single-quoted with `'` doubled by `PostgreSqlDialect`, which also owns the syntax of the statements (`CREATE TYPE ... AS ENUM`, `~`, `&`).
- **The constraint name is deterministic and within PostgreSQL's 63-byte limit.** `<table>_<column>_enum_check` (not `_check`, the name PostgreSQL gives an inline column check, which would collide with it, 42710), where the table is the mapped table name without its schema. If that is more than 63 UTF-8 bytes, the generator shortens it to a prefix of `<table>_<column>` cut at a character boundary, then `_`, then eight hex digits of a stable hash of the full `<table>_<column>`, then `_enum_check`, so the result is at most 63 bytes. The generator computes it; the runtime only quotes it. Two columns of one table have different names because column names are unique (TORP0006).
- **For creation.** The DDL creates the type and the constraint; it does not evolve them. Adding a member to an enum later is a migration of its own: `ALTER TYPE … ADD VALUE` for a native enum, `DROP CONSTRAINT` then `ADD CONSTRAINT` (the name is in `AddEnumConstraintDdl.ConstraintName`) for a text, integer or flags column.
- **Order.** A native `CREATE TYPE` comes before any statement that uses it; constraints follow, ordered by table, then name. The same native type named by several columns appears once; two columns that give one native type name different labels are an `InvalidOperationException` when the statements are read.
- **A flags constraint needs no `IN` list** because the declared mask bounds the column; a `[Flags]` enum with no declared member has the mask `0` and allows only 0. Any other enum with no member is refused (TORP0106).

**The model (core builds nodes, the dialect writes text).** `ISqlDialect` is the single authority on a dialect's text, so the statements are syntax nodes written by `ISqlDialect.Write`, like every other statement:

- `Torpor.Sql.Syntax`: `CreateEnumTypeStatement` (a `DatabaseTypeName` and its labels) and `AddEnumCheckConstraintStatement` (a `TableName`, the constraint name and an `EnumCheck`), with the check as a closed hierarchy of expressions, `TextEnumCheck` (`col IN ('a', 'b')`), `NumericEnumCheck` (`col IN (0, 1)`) and `FlagsEnumCheck` (`(col & ~7) = 0`). Five new `ISqlDialect.Write` overloads, one per node, with no default implementation, so a dialect that cannot write one fails to compile. `PostgreSqlDialect` writes them (a negative mask as `~(-8)`, quotes doubled in labels). A decorator dialect sees the check inside the constraint, because the statement writes it with `Accept`.
- `Torpor.Sql.DatabaseTypeName`: a value object (`name` or `schema.name`, unquoted, exact case) beside `TableName`. **The name is spelled one way**: `mood` and `public.mood` are two names to Torpor, and two spellings of one type produce two `CREATE TYPE`; the PostgreSQL default schema is not applied. Two columns that give one spelling different labels are an `InvalidOperationException`.
- `Torpor.Sql.Enums` (not `Torpor.Mapping`, which does not depend on `Torpor.Sql`): `EnumColumnDefinition`, an abstract class with one sealed variant per storage, each with its own data and its own DDL: `TextEnumColumn` (labels), `NumericEnumColumn` (values), `FlagsEnumColumn` (mask) and `NativeEnumColumn` (type and labels). The `Of` factories are the public contract with generated code. `Torpor.Mapping` keeps only the DSL: `EnumColumnMapping`, `EnumNaming`, `EnumNames<T>`.

**The API (small, public, no database needed):**

- `MappingCatalog.AddEnumColumn(EnumColumnDefinition)` and `MappingCatalog.EnumColumns`: the catalog is a registry and only lists what was registered.
- `EnumDdlScript.For(IEnumerable<EnumColumnDefinition>, ISqlDialect)` (in `Torpor.Sql.Enums`) builds the nodes, has the dialect write them, and returns `EnumDdlStatement`s: `CreateEnumTypeDdl` (the `DatabaseTypeName` and the SQL) before `AddEnumConstraintDdl` (the `TableName`, the constraint name and the SQL), each once, in a stable order. A migration that cannot build a session factory (no connection yet) calls `TorporMappings.AddTo(catalog)` and then `EnumDdlScript.For(catalog.EnumColumns, dialect)`.
- `SessionFactory.EnumDdl()` is the shortcut for the factory's own dialect (`Provider.Dialect`).
- The generated `AddTo` registers `catalog.AddEnumColumn(TextEnumColumn.Of(...))`, `NumericEnumColumn.Of(...)`, `FlagsEnumColumn.Of(...)` or `NativeEnumColumn.Of(...)`, with the table, the column, the constraint name (or the type) and the values or labels, all computed at compile time.

**Chosen over** a generated member of `<Stem>Columns` (that class describes criteria; the text depends on the dialect, which only the catalog or the factory knows, so a member there would need the dialect as a parameter and a second copy of the rule), over DDL text assembled in the core (the PostgreSQL syntax would sit outside the dialect port, and a second dialect would have to fork the core) and over a Torpor-run migration (Torpor runs no DDL).

**Proved by** a PostgreSQL scenario (Decision 8, slice 5) that applies the emitted text to its tables, inserts an out-of-range value with plain SQL (`23514` for the constraint, `22P02` for a native label), and inserts a valid one.

## Deviations from NHibernate

| # | NHibernate | Torpor | Why |
|---|---|---|---|
| D1 | `Type<EnumStringType<T>>()` | `.AsString()` (and `.AsInteger()`) | Torpor's DSL has no `Type<>`; the name keeps "String" |
| D2 | No native enum | `.AsNativeEnum("type")` | The owner's request; PostgreSQL has the type |
| D3 | An undeclared integer is returned silently (observed) | Throws, naming column and value | An unknown value in the domain is a hidden bug |
| D4 | `[Flags]` as text stored `"A, B"` (observed) | Refused (TORP0064) | A format nobody else reads |
| D5 | `byte` enum bound as `Byte` into `smallint` (observed) | Bound as `short` | Npgsql's type for `smallint`; same column |
| D6 | Names parsed by `Enum.Parse` at run time | Generated `switch` | No metadata at run time, no allocation (measured) |
| D7 | The stored name is the C# member name | A naming policy (default `PascalCase`), per-member names | Owner decision 2 |
| D8 | No constraint on an enum column | The constraint text is generated and exposed (Decision 9) | Owner decision 3 |

## Consequences

- Narrower than "just a converter": one model (`EnumStorage`) and four emission points behind the conversion are enum-specific (Decision 2); the runtime gains the four enum registration entries, the DDL nodes and the database-typed binding, nothing else.
- An enum member works end to end without a hand-written converter, in every storage, under Native AOT; the first user writes `.AsString()` for its text columns and nothing for its `[Flags]` integers.
- **Breaking:** `IParameterBinder` gains two required members (`KeyCollector` and the test binders change). An enum member mapped today without a converter changes from "fails at the driver" to "integer storage", which is a fix, not a break.
- The hand-written converters of existing mappings keep working; the sample's lower-case converter becomes `.AsString(EnumNaming.SnakeCase)`.
- **Breaking, also:** `MappingCatalog` gains `AddEnumConversion`, `AddNativeEnumConversion`, `AddEnumColumn` and `EnumColumns`, `SessionFactory` gains `EnumDdl`, `ISqlDialect` gains five `Write` overloads, and generated `AddTo` calls the first three: user assemblies are rebuilt, as every contract with generated code allows before 1.0.
- A column whose names change (a different policy) changes the stored text: Torpor does not migrate data. The constraint text of the new policy is what a migration then needs.

## Resolved questions (owner, 2026-12-10)

| # | Question | Answer |
|---|---|---|
| 1 | Require an explicit storage? | No: integer by default (Owner decision 1) |
| 2 | A naming policy? | Yes, configurable; PascalCase default; Custom per member (Owner decision 2, Decision 1b) |
| 3 | Tolerate undeclared values? | No; throw, and provide the database constraint (Owner decision 3, Decisions 4 and 9) |
| 4 | Project an enum no entity maps? | Not built; documented (Owner decision 4) |
| 5 | Factory-build check of unsupported member types? | Not built in this ADR (Owner decision 5) |
