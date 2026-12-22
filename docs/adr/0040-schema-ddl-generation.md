# ADR-0040: A create script generated from the mappings

- **Status:** Proposed
- **Date:** 2026-12-22
- **Issue:** [#101](https://github.com/danfma/torpor/issues/101) "Schema generation and migrations"
- **Diagnostics:** TORP0270 to TORP0289 (reserved; none assigned, see [Diagnostics](#diagnostics))
- **Builds on:** [ADR-0002](0002-mapping-dsl.md) (default names),
  [ADR-0013](0013-multi-tenancy.md) (tenant columns and routes),
  [ADR-0019](0019-unidirectional-one-to-many.md) (key-owning collections),
  [ADR-0021](0021-enum-mappings.md) (enum DDL as text), [ADR-0026](0026-composite-keys.md)
  (composite keys), [ADR-0027](0027-jsonb-columns.md) (`jsonb`),
  [ADR-0029](0029-schema-validation.md) (schema validation),
  [ADR-0034](0034-table-per-hierarchy-inheritance.md) (inheritance),
  [ADR-0035](0035-many-to-many-collections.md) (join tables),
  [ADR-0036](0036-element-collections.md) (element tables)
- **Evidence:** code is cited at `875e020e`. NHibernate is cited from its source at tag `5.7.1`,
  EF Core and Atlas from their documentation, read on 2026-12-22. "The probe" is a throwaway
  program described under [Evidence from a probe](#evidence-from-a-probe); it is not committed.

## Decisions for the owner

1. **Build it, how much, and when?** (a) a create script, text only; (b) also a diff against a live
   database; (c) full migrations with history; (d) nothing now, only a better guide.
   **Recommendation: (a), and stop there.** Slices 1 and 2 can start now; slice 3 waits for ADR-0034
   slice 5 and ADR-0035 slice 4. Cost: four small PRs and one new optional dialect interface.
   **(d) is an honest choice**: no user has asked for this, #101 is our own issue, and a hand-written
   script works today. The trigger to reopen would be the first new project that starts from the
   mappings instead of from a database, or the second report of a hand-written script that schema
   validation rejected.
2. **The tenant column in keys and indexes** (`TenantId(...)` mappings). The mapping says only `id`.
   - (a) The tenant comes first everywhere: `PRIMARY KEY (tenant_id, id)`, foreign keys
     `(tenant_id, x_id)`, collection indexes `(tenant_id, x_id)`, and a join table's
     `PRIMARY KEY (tenant_id, <owner key>, <target key>)`.
   - (b) `PRIMARY KEY (id)` plus `UNIQUE (tenant_id, id)`: ids are unique across tenants, and foreign
     keys still include the tenant. Each tenant table pays for a second unique index.
   - (c) `PRIMARY KEY (id)` and foreign keys on `(x_id)` only: smallest, but the database accepts a
     reference to another tenant's row.

   **Recommendation: (a).** The sample and our scenarios write this key by hand. ADR-0013 prefers it
   for client-assigned ids, and also allows a global id as the primary key. Cost: wider indexes, and
   the script says something the mapping does not. Changing a primary key later means rebuilding it
   and every foreign key to it.
3. **Foreign keys, indexes and deletes.** Emit foreign keys and indexes, or only tables and primary
   keys? And should any foreign key say `ON DELETE CASCADE`? **Recommendation: emit every foreign
   key, with no `ON DELETE`, one index per collection key, and one on a join table's target key.**
   Cost: deleting a many-to-many target that still has join rows fails with `23503`, unless the user
   unlinks it first or edits the script (ADR-0035 leaves that choice to the user). A team that wants
   no foreign keys removes those statements.
4. **Constraint and index names, which become a contract.** (a) the names PostgreSQL itself gives:
   `<table>_pkey`, `<table>_<every column>_fkey`, `<table>_<every column>_idx`, shortened with a hash
   over 63 bytes; (b) our own style, or NHibernate's `FK_` prefix. **Recommendation: (a)**, so a
   generated and a hand-written schema agree. Cost: later migrations name these constraints, so a
   later change of the rule breaks them. The names include the tenant, so they follow question 2.
5. **Column defaults: types, and a table that two entities share.**
   - Types: `string` and `char` as `text`, `decimal` as `numeric` without precision, `DateTime` as
     `timestamp with time zone`, `TimeSpan` as `interval`.
   - Two entities can map one table. If only one maps a `NOT NULL` column, an insert through the other
     fails. Options: (a) write `NOT NULL`; (b) write it nullable; (c) refuse the script.

   **Recommendation: these types, and (a).** It is what schema validation expects: with (b), our own
   validation reports `ColumnAllowsNull`. (c) also blocks an entity that only reads part of a table.
   Cost: that insert fails with `23502`, and the guide must say so. Changing a type later can rewrite
   a table; removing a `NOT NULL` later is cheap, and adding one to a table with data is not.
6. **Should the DSL grow** (`Length`, `Precision`, `Unique`, `Index`, `Check`, `Default`, `SqlType`)?
   **Recommendation: no, not in this ADR.** The user edits the script. Cost: a regenerated script
   does not contain those edits. The first candidate later is `SqlType`, then `Unique`.
7. **Delivery, and the method's name.** (a) a runtime method that returns text; (b) an MSBuild target;
   (c) a `dotnet` tool. Named `SessionFactory.GenerateSchemaCreationScript()`, NHibernate's own name
   for the method that only returns text, or `SchemaDdl()`, beside today's `EnumDdl()`?
   **Recommendation: (a), with the NHibernate name.** Cost: the user writes about three lines to print
   the script, and one class has two naming styles.

**What it is worth today.** It saves typing at the start of a project, and it removes a class of
mistakes: a wrong type, a forgotten `NOT NULL`, a missing enum constraint. It also helps our own
tests, whose PostgreSQL scenarios write their tables by hand in 24 files. It does nothing for an
existing database, which is the case Torpor was designed for, and it does not solve the hard part of
schema work, which is changing a table that has data.

## Context

### The rule: Torpor runs no DDL

The rule is written in four places: the guide ("Torpor runs no DDL", `docs/guide/migrations.md:3`),
the specification (`docs/specification.md:119` and `:409`), ADR-0021 Decision 9
(`docs/adr/0021-enum-mappings.md:202`) and ADR-0029 (`docs/adr/0029-schema-validation.md:29`).
The reasons are:

- The schema belongs to the application and to its migration tool. A library that changes it at
  start-up needs rights the application should not have in production.
- Torpor must work with a database that exists. A missing table is a finding, not a task.
- Building a factory sends nothing to the database (ADR-0029, "Deviations from NHibernate").

**Text out keeps the rule.** ADR-0021 already does it: `SessionFactory.EnumDdl()`
(`src/Torpor/Sessions/SessionFactory.cs:73`) returns statements that a person or a tool applies.
This ADR extends that from enum columns to tables. No Torpor API gains an `execute` flag.

**Default names are a contract.** ADR-0002 says that changing the snake_case convention "breaks
existing tables" (`docs/adr/0002-mapping-dsl.md:56`). A create script makes the contract larger:
names of primary keys, foreign keys and indexes appear in databases and in later `DROP CONSTRAINT`
statements. They must be right in the first release.

### What the compiled catalog knows

`CompiledCatalog.ExpectedTables()` (`src/Torpor/Sessions/CompiledCatalog.cs:132`) already lists every
table and column for schema validation. It is close to a `CREATE TABLE`.

| Subject | Known today | Script | Gap: who fills it |
|---|---|---|---|
| Column type | Provider type and named database type (`src/Torpor/Sql/ColumnDefinition.cs:75`, `:81`) | One default per type (Decision 3) | A provider type with no default: refused, the user is told (Decision 6) |
| Length, precision, scale | No | `text`, `numeric` | User edits; validation accepts any |
| Nullability | Yes (`ColumnDefinition.cs:78`) | `NOT NULL` | None |
| Primary key | Key columns (`src/Torpor/Sql/EntityShape.cs:72`) | Yes | Tenant prefix: owner question 2 |
| Foreign key | Every mapped edge (`src/Torpor/Sessions/Associations/EntityAssociations.cs:36`, `:42`, `:48`) | Yes | A key mapped as a plain field is not an edge: user adds it |
| Unique | No | No | User edits; later DSL candidate |
| Index | Only which columns a collection loads by | One per collection key, tenant first | User edits for query indexes |
| Check | Enum columns only | Enum checks | User edits |
| Default | No | No | None needed: an insert writes every mapped column it owns |
| `xmin` version (ADR-0016) | Yes (`EntityShape.cs:88`) | Column left out | None: it is a system column |
| Native enum (ADR-0021) | Type and labels | `CREATE TYPE` first | None |
| `jsonb` (ADR-0027) | Database type | `jsonb` | GIN indexes: user edits |
| Key-owning collection (ADR-0019) | The child's extra column (`CompiledCatalog.cs:212`) | `NOT NULL` column (nullable when the child is a subtype), foreign key, index | Validation does not compare this column's nullability |
| Element table (ADR-0036) | Columns, owner key, tenant | Yes, with no primary key | None: duplicates are legal in a bag |
| Join table (ADR-0035) | Not in the catalog yet | Slice 3: primary key on tenant and both keys, second index on the target key | Waits for #94 |
| Discriminator (ADR-0034) | Column and `NOT NULL` (`CompiledCatalog.cs:460`) | Yes | Its `CHECK`, when not an enum: ADR-0034 deferred it |
| Subtype columns (ADR-0034) | Always nullable (`CompiledCatalog.cs:461`) | Nullable | Conditional `CHECK`: user edits |
| Tenant column (ADR-0013) | Yes (`EntityShape.cs:99`) | `NOT NULL` | Row-level security: user edits |
| Schema per tenant (ADR-0013) | The mapping is unqualified | Unqualified names | The user sets `search_path` (Decision 7) |
| Composite key (ADR-0026) | Column order | Composite keys | None |

The user should fill most gaps because Torpor would not use the answer. A length or a unique
constraint in the mapping would change no statement that Torpor sends.

### Prior art: NHibernate

- **`SchemaExport`** creates the whole schema. Its `Create` first runs the drop script and then the
  create script, and it can execute, print, or both (`SchemaExport.cs:109`). Below it,
  `Configuration.GenerateSchemaCreationScript(dialect)` only returns `string[]`
  (`Configuration.cs:932`). It writes tables first, then indexes and foreign keys with
  `ALTER TABLE`. Lengths come from the mapping, or a default of 255 (`Column.cs:16`).
- **`SchemaUpdate`** reads the database and adds what is missing. It never drops, renames or changes
  the type of a column: a column that exists is skipped (`Table.cs:645-649`). Two behaviours explain
  why people avoid it in production:
  - A missing `NOT NULL` column that has no default is added **without** `NOT NULL`, silently
    (`Table.cs:656-669` writes the null clause only when there is a default).
  - A statement that fails is logged and collected, and the loop goes on
    (`SchemaUpdate.cs:204-208`). The setting `hbm2ddl.throw_on_update` is off by default. The
    database can stay half updated.
- The Hibernate ORM 6.6 user guide says that the `update` option "is not suitable for a production
  environment" and recommends versioned scripts (section 29.1). We did not find the same sentence in
  the NHibernate reference pages we read.

### Prior art: EF Core

EF Core compares the model with a **snapshot of the old model** kept in source control, and writes a
migration. It records applied migrations in a history table and can take a database lock. It is a
large subsystem and still needs a person: its guide shows a property rename scaffolded as a drop and
an add, which loses the data unless someone edits it. The guide recommends SQL scripts when the SQL
must be reviewed before it runs.

### Evidence from a probe

The probe is about 120 lines over the internal catalog. It wrote a script, ran it on an empty
PostgreSQL 18, and called `ValidateSchemaAsync` on the result. Its tenant foreign keys and indexes
did not yet follow Decisions 4 and 5: their names, and the index columns, left the tenant out.

| Run | Result |
|---|---|
| All generated mappings of `Torpor.Npgsql.Scenarios`: 84 tables, 33 foreign keys | No findings, with `(id)` and with `(tenant_id, id)` keys |
| The Ordering persistence assembly, compared by `pg_dump -s` with the hand-written `orders.postgresql.sql` | Same tables, columns, constraints, index **and names** |
| The same program published with Native AOT (osx-arm64) | No findings; output byte-identical to the JIT run |
| A data source that points to a closed port | The script is built: no connection is needed |

The comparison left out `order_notes`, which another assembly maps, and the ownership lines of the
`public` schema, which the probe had recreated. The scenarios contain no generated inheritance
mapping, so **ADR-0034 was not covered**, and no two entities that share a table. One generated name
had 68 bytes, and PostgreSQL cut it to 63 without an error (Decision 5).

## Decision

### 1. Scope: a create script for an empty schema, and nothing after that

Torpor writes the script that creates what the mappings need. It does not write `ALTER` for an
existing table, `DROP`, or data changes. It keeps no history and no snapshot.

| | (a) Create script | (b) Diff with a live database | (c) Full migrations | (d) Guide only |
|---|---|---|---|---|
| Helps a new project | Yes | Yes | Yes | A little |
| Helps an existing database | No | Yes, with review | Yes | No |
| New code | Small: the model exists | Large: the reader has no keys, foreign keys or indexes (`src/Torpor/Sql/Schema/PostgreSqlSchemaReader.cs:98` reads checks only) | Very large | None |
| Can lose data | No | Yes: a rename looks like a drop and an add | Same, plus wrong history | No |
| Competes with | Nothing | Atlas | EF Core, Flyway, DbUp, Atlas | Nothing |

**Why stop before (b).** A diff tool must know the whole database: views, triggers, partitions,
indexes that the mappings never mention. Torpor knows only its mappings, so it would report a
user's own index as unknown. Tools that own this problem can use our script as input. Atlas has an
`external_schema` source that runs a program, reads the SQL it prints as the desired state, and
`atlas migrate diff` writes the migration. So (a) gives most of (b) to those who want it. We did not
run Atlas with our output, and we did not verify which Atlas edition or login it needs.

**Without any tool**, the user commits the script as `schema.sql` and a test compares it with a new
one. A mapping change then shows as a diff in review, and the person writes the `ALTER` by hand.
`ValidateSchemaAsync` checks the result.

### 2. API

```csharp
SchemaCreationScript script = factory.GenerateSchemaCreationScript();

string text = script.ToString();                    // the whole script, "\n" line ends
IReadOnlyList<SchemaDdlStatement> all = script.Statements;
```

- `SchemaCreationScript` and `SchemaDdlStatement` are new types in `Torpor.Sql.Schema`. A statement
  has its `Sql`, and one sealed record exists per kind (schema, type, table, check, foreign key,
  index), like `EnumDdlStatement` today. A caller that wants no foreign keys filters by type.
- It is synchronous and opens no connection. A factory over a data source that never connects is
  enough, so it works in a unit test.
- It lives on the factory, not on `MappingCatalog`: edges, element tables and tenant columns are
  resolved only when the catalog is compiled (`CompiledCatalog.cs:482`).
- `EnumDdl()` stays. Its statements are part of the new script, with the same text.
- It works under every `TenantIsolation`. It describes mappings, not a route.

### 3. Types: one default per provider type

The validation table lists several accepted types per provider type
(`src/Torpor/Sql/Schema/PostgreSqlTypes.cs:13-34`). The script needs one. Most have only one. The
choices are `string` and `char` as `text`, `DateTime` as `timestamp with time zone` (the guide
already prefers it), and `TimeSpan` as `interval`. An array is its element's type with `[]`. A named
database type (`jsonb`, a native enum) is written as named. A unit test asserts that validation
accepts every default, so the two tables cannot drift apart.

### 4. Keys, foreign keys and indexes

- **Primary key:** the identifier's columns, in mapping order. For a tenant-owned entity, the tenant
  column comes first: `(tenant_id, id)`. ADR-0013 asks for tenant-consistent foreign keys with a
  matching unique constraint, prefers tenant-qualified keys for client-assigned ids, and allows a
  globally assigned id as the primary key (`docs/adr/0013-multi-tenancy.md:602-609`). A join table's
  key is its tenant column, the owner key and the target key, with a shared column written once. A
  composite identifier that already holds `tenant_id` (ADR-0026) has no `TenantId(...)` column to add.
- **Foreign keys:** one per many-to-one edge, key-owning collection, element table and join side.
  When the target is tenant-owned, the tenant column is added on both sides. A global entity cannot
  reference a tenant-owned one (TORP0043), so that case does not arise. The default
  `MATCH SIMPLE` is kept: a null reference beside a non-null tenant must pass.
- **No `ON DELETE`.** Torpor orders and runs its own deletes. A database cascade would remove rows the
  session still tracks. The cost for a many-to-many target is in owner question 3
  (`docs/adr/0035-many-to-many-collections.md:587-591`).
- **Indexes:** one per collection key, because lazy loads and cascades filter by it. For a tenant-owned
  table it is `(tenant_id, <collection key>)`, the columns of its foreign key. A join table gets a
  second index on the tenant and the target key, for inverse loads and target deletes. No index is
  written when its columns are already the start of the primary key. PostgreSQL does not index foreign keys
  by itself; a reference without a collection gets no index, and the guide says so.

### 5. Names

`<table>_pkey`, `<table>_<columns>_fkey`, `<table>_<columns>_idx`, and today's
`<table>_<column>_enum_check`. The first three are the names PostgreSQL gives when the SQL names
nothing, and `<columns>` is every column, the tenant included: PostgreSQL 18 names an unnamed
`FOREIGN KEY (tenant_id, order_id)` on `lines` `lines_tenant_id_order_id_fkey`. So a generated and a
hand-written schema agree, up to 63 bytes.

- A name over 63 bytes is shortened with a hash, as `EnumConstraintName` does today
  (`src/Torpor.Generators/Mapping/Enums/EnumConstraintName.cs:21-35`). That rule and `StableHash` are
  internal to the generator. They move to `src/Shared`, which both projects already compile.
- Two objects of one schema with the same name are an error. This can happen: PostgreSQL keeps
  tables and indexes in one namespace, and table `a_b` with column `c` gives the same name as
  table `a` with column `b_c`.

### 6. Refusals: loud, complete, never a guess

`GenerateSchemaCreationScript` throws one `InvalidOperationException` that lists **every** problem:

- a provider type with no default database type;
- an entity with no column definitions (a hand-written persistence, ADR-0029 Decision 3);
- two entities on one table that disagree about a column or a key. Validation keeps the first
  definition today (`src/Torpor/Sql/Schema/ExpectedTable.cs:26-32`), which is fine for a check and
  wrong for a script;
- a name collision, or a dialect without DDL support;
- until slice 3, a table-per-hierarchy root.

A reference to an unregistered entity cannot reach the script: building the factory already fails
(`src/Torpor/Sessions/Tracking/FlushRanks.cs:112`,
`src/Torpor/Sessions/Associations/CollectionEdges.cs:107-112`).

A `NOT NULL` column that only one entity of a shared table maps is **not** refused (owner question 5).
It stays `NOT NULL`, as validation expects (`src/Torpor/Sql/Schema/SchemaComparer.cs:283`).

The weak point is the first one: a single unusual converter blocks the whole script. If a user meets
it, `SqlType` (NHibernate's name, on `IColumnMapper`) is the fix.

### 7. Order, determinism and safety

- **Order:** schemas, native enum types, tables, enum checks, foreign keys, indexes. Foreign keys are
  separate `ALTER TABLE` statements, as in NHibernate, so table order never matters.
- **Circular foreign keys.** A self-reference or a cycle between entity **types** is refused
  (TORP0031, `docs/adr/0008-many-to-one.md:269-272`). Two entities on one table can still give a table
  that references itself, or a cycle between tables; the order above handles both. A tree maps
  `parent_id` as a plain field, so **the script has no foreign key for it**. The user adds it.
- **Stable output:** tables are sorted by schema and name with ordinal comparison. They cannot follow
  catalog order: an entity's slot is a process-wide counter (`src/Torpor/Sessions/EntitySlot.cs:17`),
  so it depends on which type was used first. Columns keep mapping order. In a table that two entities
  share, the entities are taken in ordinal order of their names, because today's column order there
  follows the slots too (`CompiledCatalog.cs:152`). The text has no date, no version and no
  machine-specific line ends.
- **Quoting:** every identifier goes through `ISqlDialect.QuoteIdentifier`
  (`src/Torpor/Sql/Dialects/PostgreSqlDialect.cs:32`), as in Torpor's own statements.
- **Destructive changes are never written.** There is no `DROP`. Tables use plain `CREATE TABLE`, not
  `IF NOT EXISTS`: on a database that has the table, the script must stop, not skip it. Only
  `CREATE SCHEMA` uses `IF NOT EXISTS`, because schemas are often shared.
- **Schema per tenant:** the names are unqualified, so the runner sets `search_path` first. Running it
  on a Torpor tenant route fails, as ADR-0013 warns (`docs/adr/0013-multi-tenancy.md:85-87`).

### 8. Where the code lives

- `Torpor.Sql.Schema`: `ExpectedTable` gains its primary key, foreign keys and indexes. Validation
  and script then read **one** model. `CompiledCatalog` keeps building it.
- `Torpor.Sql.Syntax`: new statement nodes, written by an optional `ISchemaDdlDialect`, separate from
  `ISqlDialect` for the same reason as `IJsonSqlDialect` (`src/Torpor/Sql/Syntax/IJsonSqlDialect.cs:27`):
  a dialect without it still compiles. `PostgreSqlDialect` implements it.
- No reflection and no runtime code generation. Nothing runs on a session path, so batching,
  tenancy checks and allocations do not change.

### 9. Delivery

| | Runtime method | MSBuild target | `dotnet` tool |
|---|---|---|---|
| Finds the catalog | The user passes it, as for a session | Must load the built assembly inside the build | Must load it by path |
| `TorporMappings` is `internal` (`src/Torpor.Generators/Mapping/Emission/MappingRegistryEmitter.cs:15`) | No problem | Needs reflection | Needs reflection |
| Several mapping assemblies | The user registers them | Needs configuration | Needs configuration |
| Native AOT | Works in the AOT binary (probe) | Reads the IL assembly before AOT | Same; it cannot read the native binary |
| Cost to us | None beyond the API | Load contexts, target frameworks | Same, plus a package to version |

The catalog exists only in the user's assembly, and the user already has code that builds it. The
generator cannot write the script either: it sees one compilation and knows no dialect. So the
recommended use is a test that keeps `schema.sql` current, or three lines in `Program.cs`:

```csharp
if (args is ["schema"])
{
    Console.Write(factory.GenerateSchemaCreationScript());
    return;
}
```

A tool can be added later over the same method. The probe did load an internal `TorporMappings` by
reflection under JIT, so that path is open.

## NHibernate comparison and deviations

| NHibernate 5.7.1 | Torpor | Reason |
|---|---|---|
| `SchemaExport` can execute, and `Create` drops first | Text only, no drop | Correctness: Torpor runs no DDL |
| `hbm2ddl.auto` acts when the factory is built | No such option | Correctness: building a factory sends nothing |
| `SchemaUpdate` | Not built | Correctness: silent loss of `NOT NULL`, partial updates |
| `GenerateSchemaCreationScript(dialect)` on `Configuration`, returns `string[]` | On `SessionFactory`, returns typed statements | Torpor has no `Configuration`; the factory knows the dialect |
| Strings have length 255 by default | `text` | No invented limit |
| Foreign key names start with `FK_` by default | PostgreSQL's own names | Same names as unnamed, hand-written SQL |
| `Length`, `Unique`, `Index`, `Check`, `Default`, `SqlType` on the column mapper | Not in the DSL | Scope: see owner question 6 |

## Diagnostics

None is assigned. Every refusal needs the whole catalog or the dialect, and the generator sees
neither. The range stays reserved for DSL options such as `SqlType`, if they are accepted.

## Alternatives rejected

- **Create the script from a live database that Torpor validated.** That is `pg_dump`.
- **An additive diff** (only `ADD COLUMN` and `CREATE TABLE`). This is `SchemaUpdate`. Adding a
  `NOT NULL` column to a table with rows needs a value that only a person knows.
- **New overloads on `ISqlDialect`**, as ADR-0021 did. They break every other dialect for a feature it
  may never support.

## Slices

1. **One schema model.** `ExpectedTable` gains keys, foreign keys and indexes; the naming rule moves
   to `src/Shared`. No public API. *Exit:* existing validation tests and every enum constraint name are
   unchanged; unit tests cover names at 63 and 64 bytes, collisions and the tenant key.
2. **The script.** Syntax nodes, `ISchemaDdlDialect`, the public API, the refusals. *Exit:* golden text
   for the sample; the round trip below under JIT and Native AOT. Table-per-hierarchy roots are
   refused with a clear message until slice 3.
3. **Inheritance and join tables.** *Exit:* a hierarchy and a join table in the round trip, with a
   subtype reference and a key-owning collection on a subtype, whose key column must be nullable.
4. **Guide.** `docs/guide/migrations.md` shows the snapshot test, what to edit by hand, and recipes for
   Flyway, DbUp and Atlas. *Exit:* each recipe we print was run once. If you choose option (d), this slice
   is the whole work, and the guide only shows what a mapping expects of a table, what to write by
   hand, and how to run that SQL with Flyway or DbUp.

**Conflicts.** Slice 1 changes `CompiledCatalog.ExpectedTables()`. ADR-0035 slice 4 (#94) adds join
tables to the same method, and ADR-0034 slice 5 (#93) changes the same class. Slice 1 is small: merge
it before them, or rebase it after. Slice 3 cannot start before both.

## Test plan

- **Round trip.** Run the script on an empty database, then `ValidateSchemaAsync`: no findings. Cases:
  the sample, all scenario mappings, a schema-qualified table, a schema-per-tenant route.
- **The round trip is not enough.** Validation does not compare primary keys, foreign keys or indexes
  (ADR-0029, Decision 9), and both sides read the same model. A script with no primary key would
  pass. So a second test reads `pg_constraint` and `pg_index` and compares them with expected values
  written by hand.
- **Behaviour.** Some existing scenarios (references, cascades, element collections, tenancy) run on
  the generated schema instead of their own SQL.
- **Determinism.** Two **processes** that touch the entity types in opposite orders give the same bytes,
  including a table that two entities share. Two registration orders in one process prove nothing:
  a slot is fixed the first time its type is used.
- **Shared table.** The column that one entity leaves out is `NOT NULL`, validation has no findings, and
  an entity that references another entity of the same table gets a foreign key to that table.
- **Refusals.** One test per item of Decision 6, and one with several problems in one message.
- **Mutations.** Remove the sort, the tenant prefix, the `xmin` rule or the shortening: a test fails.

## Consequences

- Constraint and index names become a compatibility contract.
- Each new mapping feature must also say what it adds to the script. This is the real long-term cost.
- **Not built:** diff, `DROP`, history, applying scripts, seed data, reverse engineering, and DSL
  options for lengths, unique constraints, indexes, checks and defaults.
