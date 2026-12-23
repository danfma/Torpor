# ADR-0029: Validate the database schema against the mappings

- **Status:** Proposed; implemented with the recommended defaults (2026-12-11), revised after
  review round 1 (merged with ADR-0026's composite keys; domains, foreign tables).
- **Date:** 2026-12-11
- **Issue:** #85.
- **Amended by [ADR-0030](0030-converted-versions.md), Decision 2 (2026-12-11):** Decision 5 accepts
  `uint` on an `xid` column only, because the Npgsql binder writes a `uint` as `xid`; a version's
  `ColumnDefinition` is non-nullable even when its member is nullable.
- **Authority.** Two decisions are owner-confirmed (2026-12-11): the validation is a method the
  application can always call, **and** `Torpor.Hosting` offers an opt-in option, off by default,
  that fails startup on a mismatch (Decisions 1 and 8). Every other decision is the implementer's
  recommended default and is open for the owner (see *Open for the owner*).
- **Amended by [ADR-0040](0040-schema-ddl-generation.md) (2026-12-22):** besides the enum DDL,
  Torpor now writes a create script for an empty schema, as text. It still runs no DDL. Validation
  still does not compare the primary keys, foreign keys and indexes the script writes (Decision 9);
  it changes in one case only, described next. In a class hierarchy, a required column without a
  default that only the key of a subtype's collection is left to write is reported even when another
  entity maps the column. A database that passed before can now fail at start-up.
- **Builds on:** ADR-0004 (dialects and providers), ADR-0010 and ADR-0016 (version columns,
  `xmin`), ADR-0013 (tenancy), ADR-0019 (key-owning collections), ADR-0021 (enum storage and its
  DDL), ADR-0027 (`jsonb`). Designed to take ADR-0026 (composite keys) without rework
  (Decision 3).
- **Evidence:** the code at `369535e` (`origin/main`): `src/Torpor/Sessions/{SessionFactory,
  CompiledCatalog,EntityModel,MappingCatalog,IEntityPersistence}.cs`,
  `src/Torpor/Sessions/Associations/{CollectionEdges,OneToManyEdge}.cs`,
  `src/Torpor/Sql/{EntityShape,TableName,DatabaseTypeName}.cs`, `src/Torpor/Sql/Enums/*`,
  `src/Torpor/Sql/Providers/DatabaseProvider.cs`, `src/Torpor/Sql/Failures/*`,
  `src/Torpor.Npgsql/{NpgsqlProvider.cs,MultiTenancy/NpgsqlTenantSchema.cs}`,
  `src/Torpor.Hosting/{TorporOptions,TorporStartupValidator,TorporServiceCollectionExtensions}.cs`,
  `src/Torpor.Generators/Mapping/{EntityMap.cs,Emission/PersistenceEmitter.cs}`.

## Context

Torpor generates no DDL for tables (only the enum DDL of ADR-0021, which it never runs). A
mapping that disagrees with the database therefore fails at the first statement that touches
the difference: a missing column at the first `SELECT`, a `text` column bound as `jsonb` at the
first `INSERT`, a NULL in a column mapped to a non-nullable member at the first load of that
row. NHibernate offers `hbm2ddl validate` (`SchemaValidator`): at startup it compares the
mapped tables and columns with the database metadata and throws one exception listing every
problem. Issue #85 asks for the same.

What the runtime knows today, per entity:

- `EntityShape`: the table (with its schema, if the mapping declares one), the column names in
  ordinal order, the key ordinals (a list, already shaped for composite keys), the version
  ordinal and whether the database generates it, the tenant ordinal. No column type and no
  nullability.
- `EntityAssociations`: the many-to-one edges (their foreign key, a `KeyColumns` of one column
  per key leaf since ADR-0026, is among the shape's columns) and the one-to-many edges; a
  key-owning edge (ADR-0019) names, in `OneToManyEdge.ForeignKey`, the columns of the child's
  table that hold the owner's key, in the key's leaf order: those the child does not map, plus
  any it maps itself (a shared leaf such as `tenant_id`).
- `MappingCatalog.EnumColumns`: one `EnumColumnDefinition` per enum column (ADR-0021,
  Decision 9): numeric, flags and text storage with the name of their check constraint and the
  values or labels; native storage with the type name and labels.

The provider type and the nullability of each column exist only at compile time, in the
generator's `MappedColumn` (`ProviderType`, `NullHandling`, `Conversion`). The runtime must
learn them to compare them.

## Decisions

### 1. API: `SessionFactory.ValidateSchemaAsync`, which throws one exception listing every mismatch

```csharp
await factory.ValidateSchemaAsync(cancellationToken);           // the factory's database
await factory.ValidateSchemaAsync(tenant, cancellationToken);   // a tenant's route (Decision 7)
```

- The method is always available; the application calls it when it wants (owner-confirmed).
- It opens one connection from the provider's data source, reads the catalog, compares, closes
  the connection, and either returns or throws `Torpor.Sql.Schema.SchemaValidationException`.
  The exception's `Mismatches` (`IReadOnlyList<SchemaMismatch>`) holds **every** mismatch of the
  whole catalog, and its message lists them, one per line. The comparison never stops at the
  first one.
- `SchemaMismatch` has a `Kind` (`SchemaMismatchKind`), the `Table`, the `Column` (null for a
  table-level or type-level mismatch), the `Entity` it was found for, and a `Message`; its
  `ToString()` is the message. The mismatches are ordered by table, then column, so the message
  is stable.
- **Throw rather than return a result** (default): `await factory.ValidateSchemaAsync()` alone
  does what its name says, like NHibernate's `SchemaValidator.Validate()`, and the hosting check
  is the same call. An application that only wants to log catches the exception and reads
  `Mismatches`. A result type would let a caller forget to look at it.
- **Async only** (default): it is one round of catalog I/O at startup, and every caller we know
  of (a host, a test, a `Main`) can await. A synchronous twin would duplicate the reader for no
  caller; it can be added additively.
- A provider without a schema reader (Decision 4) makes the call fail with
  `InvalidOperationException` naming the missing `DatabaseProvider.SchemaReader`. Connection and
  catalog-query failures propagate unchanged: they are not mismatches. Both overloads are
  `async`: every failure, a usage refusal included, faults the returned task; none is thrown
  before it.
- `SchemaValidationException` and `SchemaMismatch` have internal constructors: only the
  comparison creates them.
- The catalog queries are not statements of a session, so the statement log, tracing and
  metrics of ADR-0028 do not report them.

### 2. What is compared

For every mapped entity, its table, and for every mapped column:

| Mismatch kind | When |
|---|---|
| `MissingTable` | The table (or view) is not found (Decision 6). Its columns are then not reported one by one. |
| `MissingColumn` | A mapped column is not a column of the table. |
| `ColumnType` | The column's type cannot hold the mapping's provider type (Decision 5). |
| `ColumnAllowsNull` | The column accepts NULL, but the member cannot hold null: loading a row with NULL would fail. |
| `ColumnRejectsNull` | The column is `NOT NULL`, but the member can hold null: writing null would fail. |
| `UnmappedRequiredColumn` | A column that an `INSERT` does not write is `NOT NULL`, has no default, is not an identity or generated column, so that insert would fail: a column no mapping writes, or the owner key of a key-owning collection of one subtype of a hierarchy, which only that subtype's rows write (ADR-0034, §4.2). When a nullable member maps that column too, the case is reported as `ColumnRejectsNull`. |
| `MissingEnumType` | A native enum type (ADR-0021) is not found. |
| `EnumTypeLabels` | A native enum type's labels are not exactly the mapping's labels (a missing label fails a write, an extra one fails a read). |
| `MissingEnumConstraint` | The check constraint ADR-0021 names for a numeric, flags or text enum column is not on the table, or does not involve the column. |
| `EnumConstraintValues` | The check constraint of a numeric or text enum column does not list exactly the mapping's values or labels. |

Since [ADR-0035](0035-many-to-many-collections.md), slice 4, the join table of every owning
many-to-many collection is mapped too: its owner key, target key and tenant columns, a shared column
once, each compared by type and `NOT NULL`. Its primary key and foreign keys are not compared
(Decision 9).

Which columns are mapped: every column of the shape (identifier, members, component fields,
many-to-one foreign keys, the version, the tenant column), and the owner-key column a key-owning
collection (ADR-0019) adds to its child's table. The owner-key column is compared by type (the
owner key's provider type); its nullability is not compared, because Torpor writes it only on
insert and never reads it into a member.

Nullability is compared in both directions. Both are latent failures of the same kind as a type
mismatch; an application whose `string?` member maps a `NOT NULL` column on purpose sees it
reported and can make the member non-nullable. Nullability is compared for tables and
partitioned tables only: PostgreSQL reports the columns of a view and of a materialized view as
nullable, and the NOT NULL of a foreign table is neither enforced nor reliable (PostgreSQL does
not enforce constraints on foreign tables; coordinator decision, review round 1, 2026-12-11,
Open item 11), so a foreign table declared without it would
otherwise fail startup. A domain's NOT NULL counts as the column's own, at any depth of nested
domains.

The version column is a column like the others: a counter (`Version<int|long>`) must be
`int4`/`int8` and `NOT NULL`; a generated version (`xmin`, ADR-0016) must be the system column of
type `xid`, which the reader reports as a non-nullable column of every table.

Enum check constraints: the comparison reads the values back from the constraint's definition
as the database normalizes it (Decision 5). Flags constraints (`(col & ~mask) = 0`) are compared
by presence only: the mask cannot be read back reliably from the normalized text. Enum check
constraints are compared on tables only: a view has none.

### 3. Where the runtime learns column types: generated `ColumnDefinitions`

`IEntityPersistence<TEntity, TId, TSnapshot>` gains one member with a default body:

```csharp
static virtual IReadOnlyList<ColumnDefinition> ColumnDefinitions => [];
```

`Torpor.Sql.ColumnDefinition` (public, sealed, immutable) is dialect-neutral: the column name,
the provider type (`System.Type`, the type exchanged with the driver: the converter's provider
type, `string` for text and native enums and for `jsonb`, an integer for numeric enums, `uint`
for `xmin`), whether the member accepts NULL (`IsNullable`), and the database type the binder
names, when it names one (`DatabaseType`: `jsonb` for a document, the native enum's type name).
The generator emits one definition per shape column, in shape order, as a static readonly field
of the persistence; `EntityModel` reads it once when the catalog registers the entity, and
registering it (`MappingCatalog.Add`) refuses a list that does not name the shape's columns in
order (`InvalidOperationException`).

- **Not a breaking change.** The member is `static virtual` with an empty default, so a
  hand-written persistence (the core's tests have several) keeps compiling. An entity without
  definitions is compared by table and column names only.
- **Kept out of `EntityShape`.** The shape is on the hot path of every statement and its
  telescoping `Create` overloads are being reshaped for composite keys (ADR-0026); the
  definitions are a separate, read-once list, so neither branch has to rework the other.
- **Composite keys (ADR-0026, merged).** The definitions are per column, not per member, so a
  composite identifier is one definition per key leaf and a composite many-to-one one per foreign
  key column, each with the provider type of the target's leaf; a leaf the reference shares with
  the entity's own key (`tenant_id`) is the key's column, described once. A key-owning collection's
  `ForeignKey` columns pair with the owner's key columns by position (`CompiledCatalog`'s
  expected tables: column *i* takes the definition of `owner.Shape.KeyOrdinals[i]`), and a column
  the child maps itself keeps the child's own definition, nullability included. Compiling the
  catalog refuses a key-owning collection whose key has another number of columns than its
  owner's (`CollectionEdges`, `InvalidOperationException`, the runtime guard of TORP0112), so the
  pairing can rely on equal counts and treats a difference as a broken invariant.
- **The default body.** Generated persistence always overrides `ColumnDefinitions`, so the
  `static virtual` default (an empty list) runs only for hand-written persistence in the core's
  JIT tests; it is not exercised under Native AOT.
- **Native AOT.** `typeof(...)` tokens and `Type` equality only; no reflection, no
  `MakeGenericType`. `Type.IsArray`/`GetElementType` are used for array provider types; both are
  trim- and AOT-safe.

### 4. Where the code lives: a provider seam in the core, the PostgreSQL reader beside its dialect

- `Torpor.Sql.Schema` (core, imports nothing above `Torpor.Sql`) holds the vocabulary and the
  comparison: `ISchemaReader`, the catalog snapshot it returns (`DatabaseSchema`,
  `DatabaseColumn`, `DatabaseEnumType`, `DatabaseCheckConstraint`), `SchemaMismatch`,
  `SchemaMismatchKind`, `SchemaValidationException`, and the internal, pure comparison that
  takes the expected tables, the snapshot and the reader's type rules.
- `ISchemaReader` has three members: `ReadAsync(DbConnection, IReadOnlyCollection<string>
  schemas, CancellationToken)` returns the snapshot of the search path's schemas and of the
  schemas the mappings name (a qualified table or native enum type); `Stores(ColumnDefinition, DatabaseColumn)` says whether a column's type holds a
  provider type; `Describe(ColumnDefinition)` names the accepted types for a message.
- `DatabaseProvider` gains an optional `SchemaReader` (`init`, null by default), like
  `FailureClassifier`. `NpgsqlProvider.Create` sets `PostgreSqlSchemaReader.Instance`.
- `PostgreSqlSchemaReader` lives in the core, in `Torpor.Sql.Schema`, as
  `PostgreSqlFailureClassifier` lives in `Torpor.Sql.Failures` and `PostgreSqlDialect` in
  `Torpor.Sql.Dialects`: it speaks ADO.NET only (`DbCommand`, typed getters, one text parameter
  per named schema, no arrays, so it needs neither `EnableArrays` nor an Npgsql type). It writes
  PostgreSQL's positional placeholders (`$1`, `$2`, ...) itself, as PostgreSQL SQL does, rather
  than ask the provider's binder; an unnamed `DbParameter` fills each in order, and it is the PostgreSQL
  knowledge of the core, not of the driver. `Torpor.Npgsql` only wires it.
- `Torpor.Sessions` builds the expected tables from the compiled catalog (models, collection
  edges, enum columns) and calls the comparison; `SessionFactory` exposes the method.
- `Torpor.Sql.Enums` does not know the comparison: `SchemaComparer` dispatches over the enum
  column types with a type switch, so the dependency runs one way (`Schema` uses `Enums`).
- **Works without DI**: everything above is reachable from `SessionFactory.Create`.
  `Torpor.Hosting` only calls the same method (Decision 8).

Rejected: a member of `ISqlDialect` (a public interface: adding a member breaks implementers, and
a dialect renders text, it does not run queries); the reader in `Torpor.Npgsql` (it would need
nothing from Npgsql, and another PostgreSQL driver would have to copy it).

### 5. How provider types map to PostgreSQL types

The reader reads `pg_catalog` (not `information_schema`, which hides system columns such as
`xmin` and the labels of enum types): `pg_class`, `pg_attribute`, `pg_type`, `pg_enum`,
`pg_constraint`, and `current_schemas(false)`. A column of a domain type is compared through the
domain's final base type, following nested domains with a recursive query over
`pg_type.typbasetype`; the element of an array is resolved the same way (an array of a domain over
`text` holds a `string[]`), and the domains' NOT NULL and DEFAULT count as the column's (for
nullability and for the unmapped-required rule). Types are compared by `pg_type.typname`.

| Provider type | Accepted PostgreSQL types |
|---|---|
| `bool` | `bool` |
| `byte`, `sbyte`, `short` | `int2` |
| `int` | `int4` |
| `long` | `int8` |
| `float` | `float4` |
| `double` | `float8` |
| `decimal` | `numeric`, any precision and scale |
| `char` | `bpchar`, `varchar`, `text`, `"char"` |
| `string` | `text`, `varchar` (any length), `bpchar`, `citext`, `name` |
| `Guid` | `uuid` |
| `DateTime` | `timestamptz`, `timestamp` |
| `DateTimeOffset` | `timestamptz` |
| `DateOnly` | `date` |
| `TimeOnly` | `time` |
| `TimeSpan` | `interval`, `time` |
| `byte[]` | `bytea` |
| `uint` | `xid` only (the generated version, ADR-0016; ADR-0030, Decision 2; was also `oid`, `cid`) |
| `T[]` (other than `byte[]`) | an array whose element type accepts `T` |
| `DatabaseType` named | exactly that type: `jsonb` for a document; the native enum's type, by name (and by schema when the mapping qualifies it) |
| any other provider type | not compared (a converter's provider type the reader does not know, such as an Npgsql-specific type) |

Tolerated equivalences, deliberately: `varchar(n)`, `bpchar(n)` and `text` all hold a `string`
(the mapping declares no length, so Torpor cannot know the intended one); `numeric(p, s)` with
any precision and scale holds a `decimal`; `timestamp` and `timestamptz` both hold a `DateTime`
(Npgsql picks by `DateTime.Kind`, which a schema cannot check). The tolerance has a cost: Npgsql
sends a UTC `DateTime` as `timestamptz`, and PostgreSQL's assignment cast to a `timestamp`
column converts it through the session's `TimeZone`, so the value stored shifts on write unless
that time zone is UTC (observed on PostgreSQL 18: with `America/Sao_Paulo`, `12:00+00` is stored
as `09:00`). Integer widths are exact: an
`int` member on an `int2` column reads but can overflow on write, and that is what a validation
should catch. A `json` column is reported for a document: ADR-0027 stores and binds `jsonb`
only, and a `json` column would keep the text unnormalized and unindexable as `jsonb`.

Enum check constraints: `pg_get_constraintdef` gives the normalized definition
(`CHECK ((status = ANY (ARRAY['draft'::text, 'paid'::text])))`). The reader extracts its string
literals (with doubled quotes undone) and its integer literals (bare, or quoted and cast to
`smallint`, `integer` or `bigint`, which is how PostgreSQL writes negative constants). A text
enum's constraint must list exactly the mapping's labels, a numeric enum's exactly its values,
compared as sets. The literal reading assumes `standard_conforming_strings = on` (the default
since PostgreSQL 9.1), with which `pg_get_constraintdef` writes plain `'…'` literals.

### 6. Which table is compared: the one Torpor's statements reach

A schema-qualified table (`Schema("billing")`, an earlier feature) is looked up in that schema.
An unqualified table is resolved as PostgreSQL resolves the statements Torpor sends: through the
search path of the validating connection, `current_schemas(false)`, in order; the first schema
that holds a relation of that name is the one compared. A native enum type is resolved the same
way. Names are compared exactly (ordinal): Torpor quotes every identifier, so a mixed-case
`"Gauges"` matches only `"Gauges"`. Tables, views, materialized views, partitioned and foreign
tables count as relations; a mapped schema that does not exist is a `MissingTable`. The search
path is the one of the provider's data source; a session over a supplied connection (ADR-0018)
may run with another, which validation cannot see.

### 7. Tenancy (ADR-0013)

- **Column tenancy** (`TenantIsolation.None` or `Column`): one database. `ValidateSchemaAsync()`
  validates every mapping against the factory's provider; the tenant column is a mapped column
  (`uuid NOT NULL`).
- **Database or schema per tenant** (`TenantIsolation.Database`): the factory's provider is only
  the compilation template and the provider of global sessions, and Torpor does not know the
  tenants. `ValidateSchemaAsync()` without a tenant **refuses** (`InvalidOperationException`)
  rather than validate a database the tenant sessions never use.
  `ValidateSchemaAsync(TenantIdentifier)` resolves that tenant's route exactly as `OpenSession`
  does (same compatibility check, same refusal of a tenant without a route) and validates every
  mapping against it. A schema-per-tenant route (`NpgsqlTenantSchema`) sets the search path of
  its connections to the tenant's schema, so its unqualified tables are compared in that schema,
  by Decision 6. The application validates each route it cares about.
- **Limitation under database routing:** the tables an explicit `TenantScope.Global` session
  reaches on the template provider cannot be validated, since the no-tenant call refuses; and
  `ValidateSchemaAsync(tenant)` compares every mapping with the route, so an unqualified table that
  only the template holds is reported as `MissingTable` there.
- The tenant overload under any other isolation refuses (`InvalidOperationException`): there is
  no route to select, and the no-tenant overload is the one to call.

### 8. Hosting: `TorporOptions.ValidateSchemaOnStart` (opt-in, off by default)

- Owner-confirmed: an option of `Torpor.Hosting`, off by default, that fails startup on a
  mismatch. Its name, `ValidateSchemaOnStart`, follows `ValidateMappingsOnStart` (default).
- When it is true, the existing startup validator (an `IHostedLifecycleService`) resolves the
  factory and awaits `ValidateSchemaAsync(cancellationToken)` in `StartingAsync`, so the host
  fails to start with the `SchemaValidationException` listing every mismatch. It runs even when
  `ValidateMappingsOnStart` is false (resolving the factory compiles the mappings anyway).
- **Order:** with the default sequential start (`HostOptions.ServicesStartConcurrently = false`),
  `StartingAsync` of the lifecycle validator runs before any hosted service's `StartAsync`, so
  the schema must be migrated before the host starts (the recommended way: before the host runs): by a step outside the host,
  or by an `IHostedLifecycleService` whose `StartingAsync` migrates and that is registered before
  `AddTorpor`. An application that migrates in an ordinary `IHostedService` fails startup with
  this option on.
- With database routing (`TenantIsolation.Database` or `TenantConnectionProvider`), `AddTorpor`
  refuses the option with `ArgumentException`, the exception of its neighbouring conflicting-option
  check: startup cannot know which routes to validate (Decision 7). The application validates its
  routes itself.
- When it is false (the default), nothing is sent to the database at startup, as today.

### 9. What is deliberately not compared

- **Indexes, foreign keys, primary and unique constraints.** Torpor's correctness does not
  depend on them: it orders writes by its own reference graph, with or without foreign keys
  (some schemas omit them on purpose: partitioned tables, cross-schema tenants), and it never
  relies on an index. A missing primary key would let duplicates in, but that is a data-model
  review, not a statement that fails. NHibernate's validator does not compare them either.
  A key-uniqueness check is a possible follow-up.
- **Lengths, precision and scale**: the mapping declares none (Decision 5).
- **Known limitations of the unmapped-required rule:** a NOT NULL column without a default that a
  `BEFORE INSERT` trigger fills is reported (there is no suppression hook yet); a *mapped* column
  that is `GENERATED ALWAYS` (identity or stored generated), which every insert of the mapping
  would be refused, is not reported yet. Both are follow-ups.
- **Defaults, collations, triggers, other check constraints, comments, ownership and grants.**
  Only the "required column no mapping writes" rule looks at defaults.
- **Extra tables and extra nullable or defaulted columns**: legitimate in a shared database.
- **The enum DDL itself is not run**; this ADR only reads.

## Deviations from NHibernate

NHibernate's `SchemaValidator` compares tables, columns and types (by its dialect's type names,
lengths included), not nullability, enum constraints or unmapped required columns. Torpor
compares by provider type with tolerated equivalences (it has no declared lengths), and adds
nullability, ADR-0021's enum types and constraints, and unmapped required columns, because those
are the failures its users meet. Torpor's validation is an explicit call or an opt-in hosting
option, never a factory-build side effect (NHibernate's `hbm2ddl.auto = validate` runs at
`BuildSessionFactory`): building a factory sends nothing to the database (ADR-0004).

## Consequences

- Additive public API: `SessionFactory.ValidateSchemaAsync` (two overloads),
  `DatabaseProvider.SchemaReader`, `IEntityPersistence.ColumnDefinitions` (a default-bodied
  `static virtual`), `Torpor.Sql.ColumnDefinition`, the `Torpor.Sql.Schema` namespace,
  `DatabaseTypeName.From(schema, name)` (a qualified name that is never parsed), and
  `TorporOptions.ValidateSchemaOnStart`. No existing member changes; generated code gains one
  field and one property per entity, so user assemblies are rebuilt as for any release, but
  nothing breaks for a hand-written persistence.
- Cost: none on the session path. `EntityModel` keeps one more reference. Validation is a
  handful of catalog queries over the search path's schemas and the mapped ones, proportional to
  the schema, not the data.
- A reader for another database implements `ISchemaReader`; the comparison and the API are
  shared.

## Implementation slices and tests

Each behavioural test is written and observed failing before the implementation.

1. **Core comparison.** Unit tests over a fake `ISchemaReader` and hand-built snapshots: one per
   mismatch kind, the tolerated equivalences, a view's nullability, schema-qualified and
   search-path resolution, the owner-key column, an entity without definitions, and one test
   with mismatches in several tables that asserts **all** of them are reported in one
   exception, in a stable order. The PostgreSQL type rules and the check-constraint literal
   reading are unit-tested on their own. Round 1 added: a composite owner key paired by
   position (`VaultKey(Guid, long)`, with a shared `tenant_id`), the enum constraints of a
   relation that is no table, the faulted task of a refusal, the public contract of
   `ColumnDefinition`, and the refusal of a key-owning collection whose key has another number of
   columns than its owner's (`CollectionEdgesTests`).
2. **Generator.** The emitted `ColumnDefinitions` for scalars, nullable value and reference
   members, converters, references, components, the counter and `xmin` versions, the tenant,
   `jsonb` and every enum storage, a many-to-one key (a `Guid` and a converted identifier), a
   component with a nullable field, a composite identifier with a reference sharing a key leaf,
   and a key-owning child; compiled through the harness.
3. **PostgreSQL scenarios** (`Torpor.Npgsql.Scenarios`, run under JIT by a `Container*` suite and
   under Native AOT by an `Environment*` suite): mappings covering every column kind validated
   against a matching schema (no exception), and against a deliberately broken schema (one
   exception carrying every expected mismatch); the tenant-route overload against two schema
   routes, one matching and one broken; the refusals. Round 1 added domain columns (a domain over
   a domain, a NOT NULL domain, a NOT NULL domain with a default, an array of a domain) to the
   matching schema and two NOT NULL-domain mismatches to the broken one (13 in all), and a
   catalog-rules scenario: identity and stored generated columns, a view, a partitioned table,
   mixed-case names, a component and a schema that does not exist. A foreign table is not covered
   by a scenario: it needs a foreign-data wrapper in the test database.
4. **Hosting.** The option off by default (the host starts against a broken schema, and no
   connection is opened), on (the host fails to start with the exception), and refused with
   database routing.

## Notes from the implementation

- The first run of the sample with `ValidateSchemaOnStart` found a real mismatch: the Ordering
  schema (`orders.postgresql.sql`) had no `orders_status_enum_check`, the constraint
  `factory.EnumDdl()` gives for `Order.Status`. The schema script now adds it, idempotently, and
  the sample validates its schema at startup (one line in `Program.cs`), under JIT and in the Native
  AOT run of the pre-commit hook.
- PostgreSQL 18 writes `level IN (-1, 1, 2, 3)` back as
  `(level = ANY (ARRAY['-1'::integer, 1, 2, 3]))`; the reader's literal parsing is exercised by the
  scenarios against Torpor's own enum DDL and against a hand-written constraint.
- The first reader read every non-system schema. The Native AOT run of the scenarios then failed
  with `XX000: could not open relation with OID …`: `pg_get_constraintdef` met the constraint of
  a table another test was dropping at that moment. The reader now reads only the search path's
  schemas and the schemas the mappings name (Decision 4). A table of those schemas dropped while
  the catalog is read can still fail the read; validation is meant for a quiet startup, not for a
  migration running at the same time.
- The `Torpor.Hosting` tests use a fake reader over a data source whose connections open without a
  server; the PostgreSQL behaviour is covered by the scenarios.

## Open for the owner

1. Throw vs. a result type (Decision 1), and async only.
2. Nullability in both directions (Decision 2); `ColumnRejectsNull` could be a warning instead.
3. The `UnmappedRequiredColumn` rule (Decision 2), which goes beyond the issue.
4. The tolerated equivalences of Decision 5 (`timestamp` for `DateTime`, any `varchar(n)`).
5. Refusing the no-tenant overload and the hosting option under database routing (Decisions 7
   and 8) instead of validating the template database, with the limitation of Decision 7:
   template-only tables are not validated, and `ValidateSchemaAsync(tenant)` reports them as
   missing.
6. Names: `ValidateSchemaAsync`, `SchemaValidationException`, `SchemaMismatch(Kind)`,
   `ColumnDefinition`, `ISchemaReader`, `DatabaseProvider.SchemaReader`,
   `TorporOptions.ValidateSchemaOnStart`.
7. The contract shape of Decision 3: a default-bodied `static virtual` list on
   `IEntityPersistence`, kept out of `EntityShape`.
8. The PostgreSQL reader in the core (Decision 4) rather than in `Torpor.Npgsql`.
9. Not comparing keys, foreign keys and indexes (Decision 9).
10. A `json` column reported for a document (Decision 5), and flags constraints compared by
    presence only (Decision 2).
11. Foreign tables: their nullability is not compared (Decision 2; coordinator decision, review
    round 1, 2026-12-11), since PostgreSQL does not enforce their NOT NULL.
