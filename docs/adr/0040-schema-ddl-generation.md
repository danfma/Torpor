# ADR-0040: A create script generated from the mappings

- **Status:** Accepted (2026-12-22; owner accepted the recommended answers)
- **Date:** 2026-12-22
- **Issue:** [#101](https://github.com/danfma/torpor/issues/101) "Schema generation and migrations"
- **Diagnostics:** TORP0270 to TORP0289 (reserved, none assigned: every refusal needs the whole catalog
  or the dialect, which the generator does not see)
- **Builds on:** ADRs [0002](0002-mapping-dsl.md) (names), [0013](0013-multi-tenancy.md) (tenants),
  [0019](0019-unidirectional-one-to-many.md) (key-owning collections), [0021](0021-enum-mappings.md)
  (enum DDL), [0026](0026-composite-keys.md) (composite keys), [0027](0027-jsonb-columns.md) (`jsonb`),
  [0029](0029-schema-validation.md) (validation), [0034](0034-table-per-hierarchy-inheritance.md)
  (inheritance), [0035](0035-many-to-many-collections.md) (join tables) and
  [0036](0036-element-collections.md) (element tables)
- **Evidence:** code is cited at `875e020e`. NHibernate is cited from its source at tag `5.7.1`,
  EF Core and Atlas from their documentation, read on 2026-12-22. "The probe" is a throwaway
  program described under [Evidence from a probe](#evidence-from-a-probe); it is not committed.

## Decisions taken by the owner

1. **Torpor writes a create script for an empty schema, as text, and stops there.** No diff, no
   migration history, no execution. Slices 1 and 2 can start now; slice 3 waits for ADR-0034 slice 5
   and ADR-0035 slice 4. *Cost:* four small PRs and one optional dialect interface.
2. **The tenant column comes first in every key and index** of a `TenantId(...)` entity: primary key,
   foreign keys, collection indexes, and a join table's key. A foreign key to a global target leaves it
   out, and so does the index of that target in a join table (Decision 4, amended). *Cost:* wider
   indexes, and the script says
   something the mapping does not. Changing a primary key later rebuilds it and every foreign key to it.
3. **Every mapped foreign key is written, without `ON DELETE`,** with one index per collection key and
   one on a join table's target key. *Cost:* deleting a many-to-many target that still has join rows
   fails with `23503`, unless the user unlinks it first or edits the script (ADR-0035).
4. **Constraint and index names are the ones PostgreSQL gives,** shortened with a hash over 63 bytes.
   *Cost:* they are a contract: later migrations name them, so the rule cannot change.
5. **Default types are those of Decision 3, and a table that two entities share keeps `NOT NULL`** for a
   column that only one of them maps. *Cost:* an insert through the other entity fails with `23502`.
   Changing a type later can rewrite a table; removing a `NOT NULL` later is cheap.
6. **The mapping DSL does not grow** (`Length`, `Precision`, `Unique`, `Index`, `Check`, `Default`,
   `SqlType`). *Cost:* the user edits the script, and a new script does not contain those edits.
7. **Delivery is one runtime method, `SessionFactory.GenerateSchemaCreationScript()`,** NHibernate's
   name. No MSBuild target and no `dotnet` tool. *Cost:* about three lines of user code, and two naming
   styles beside `EnumDdl()`.
8. **The script refuses a database type it does not create** (an extension type such as `citext`, or
   a domain), decided on 2026-12-22. Allowing such types by explicit opt-in is approved and not built.
   *Cost:* until then, one such column blocks the whole script.

**What it is worth.** It saves typing at the start of a project, and it prevents a wrong type, a
forgotten `NOT NULL` or a missing enum constraint. It does nothing for an existing database, and it
does not solve the hard part, which is changing a table that has data.

## Context

### The rule: Torpor runs no DDL

The rule is in `docs/guide/migrations.md:3`, `docs/specification.md:119` and `:409`, ADR-0021
(`docs/adr/0021-enum-mappings.md:202`) and ADR-0029 (`docs/adr/0029-schema-validation.md:29`). The
schema belongs to the application and its migration tool; an application should not have DDL rights in
production; and Torpor must work with a database that already exists.

**Text out keeps the rule**, as `SessionFactory.EnumDdl()` already does
(`src/Torpor/Sessions/SessionFactory.cs:73`). No Torpor API gains an `execute` flag.

### What the mappings do not know

`CompiledCatalog.ExpectedTables()` (`src/Torpor/Sessions/CompiledCatalog.cs:132`) already lists every
table and column for validation, with provider type, database type and nullability
(`src/Torpor/Sql/ColumnDefinition.cs:75-81`). Keys are in `EntityShape`
(`src/Torpor/Sql/EntityShape.cs:72`, tenant `:99`), and references and collections in
`EntityAssociations` (`src/Torpor/Sessions/Associations/EntityAssociations.cs:36-48`). The rest is for
the user to add to the script. In the mapping it would change no statement that Torpor sends.

| Missing | The script writes | The user adds by hand |
|---|---|---|
| Length, precision, scale | `text`, `numeric` | A limit, if wanted; validation accepts any |
| Unique constraints, other checks, defaults | Nothing | All of them. Torpor needs no default, except in a table that two entities share |
| Query indexes, GIN indexes on `jsonb` | Collection keys only | All of them |
| A key mapped as a plain field, such as `parent_id` of a tree | A column | Its foreign key |
| A tenant mapped as a plain field, with row-level security | A column | The tenant in keys, and the policies |
| Non-enum discriminator `CHECK`, conditional `NOT NULL` of a subtype (ADR-0034) | Nothing | Both, if wanted |
| The schema of a schema-per-tenant route | Unqualified names | `search_path` before running it |

### Prior art

- **NHibernate `SchemaExport`** drops and creates the whole schema, and can execute or print
  (`SchemaExport.cs:109`). `Configuration.GenerateSchemaCreationScript(dialect)` only returns
  `string[]` (`Configuration.cs:932`): tables first, then indexes and foreign keys with `ALTER TABLE`.
- **NHibernate `SchemaUpdate`** adds missing tables and columns to a live database. A missing
  `NOT NULL` column without a default is added **without** `NOT NULL`, silently (`Table.cs:656-669`),
  and a failed statement is logged while the loop goes on (`SchemaUpdate.cs:204-208`). The Hibernate
  ORM 6.6 user guide (section 29.1) calls the `update` option "not suitable for a production environment".
- **EF Core** compares two model snapshots, and its guide shows a rename written as a drop and an add.

### Evidence from a probe

The probe is about 140 lines over the internal catalog. It follows Decisions 3, 4, 5 and 7, runs the
script on an empty PostgreSQL 18, and calls `ValidateSchemaAsync`. It was run again with the accepted
rules on 2026-12-22.

| Run | Result |
|---|---|
| All generated mappings of `Torpor.Npgsql.Scenarios`: 84 tables, 33 foreign keys, 22 indexes | No findings; no name over 63 bytes, two shortened |
| The Ordering persistence assembly, compared by `pg_dump` with the hand-written `orders.postgresql.sql` | Same tables, columns, constraints, index and names |
| Fixtures: every type of Decision 3, a tenant collection with long names, an element table, two entities on one table | No findings; `pg_constraint` and `pg_indexes` equal a hand-written list |
| The same fixtures, entity types first used in another order | Same bytes; different bytes when the sort of Decision 7 is removed |
| Fixtures and sample published with Native AOT (osx-arm64) | Same output as JIT |
| A tenant-owned owner with a key-owning collection of a global child | PostgreSQL refuses the foreign key (`42830`), so Decision 6 refuses the mapping |

**Not covered:** inheritance, join tables, and the refusals. The sample comparison left out
`order_notes`, which another assembly maps.

## Decision

### 1. Scope: a create script for an empty schema, and nothing after that

Torpor does not write `ALTER` for an existing table, `DROP`, or data changes. A diff tool must know
the whole database: views, triggers, partitions, indexes. Torpor knows only its mappings.

After the first schema, the user commits the script as `schema.sql`, and a test compares it with a new
one. A mapping change shows as a diff in review, a person writes the `ALTER`, and `ValidateSchemaAsync`
checks the result. Atlas can draft the `ALTER` from a folder of SQL files that starts with the script
(slice 4). Atlas also documents a source (`external_schema`) that takes SQL from a program as the
desired state; we did not run it, and we did not verify which edition or login it needs.

### 2. API

```csharp
namespace Torpor.Sessions;
public sealed class SessionFactory
{
    /// <exception cref="InvalidOperationException">Decision 6; the message lists every problem.</exception>
    public SchemaCreationScript GenerateSchemaCreationScript();
}

namespace Torpor.Sql;
public abstract record DdlStatement          // internal constructor; EnumDdlStatement now derives from it
{
    public string Sql { get; }               // no final semicolon
}

namespace Torpor.Sql.Schema;
public sealed class SchemaCreationScript     // internal constructor
{
    public IReadOnlyList<DdlStatement> Statements { get; }
    public override string ToString();       // each statement followed by ";\n"; always "\n"
}
public sealed record CreateSchemaDdl(string Schema, string Sql) : DdlStatement(Sql);
public sealed record CreateTableDdl(TableName Table, string Sql) : DdlStatement(Sql);
public sealed record AddForeignKeyDdl(TableName Table, string ConstraintName, TableName Target, string Sql)
    : DdlStatement(Sql);
public sealed record CreateIndexDdl(TableName Table, string IndexName, string Sql) : DdlStatement(Sql);
```

- `CreateEnumTypeDdl` and `AddEnumConstraintDdl` (ADR-0021) are reused with the same text. `EnumDdl()`
  stays. The base record is in `Torpor.Sql` because `Torpor.Sql.Enums` must not depend on
  `Torpor.Sql.Schema` (ADR-0029, Decision 4).
- The method is synchronous and opens no connection: a data source that never connects is enough.
- It is on the factory because edges, element tables and tenant columns are resolved only when the
  catalog is compiled (`CompiledCatalog.cs:482`). It works under every `TenantIsolation`.

### 3. Types: one default per provider type

| CLR provider type | PostgreSQL type | | CLR provider type | PostgreSQL type |
|---|---|---|---|---|
| `bool` | `boolean` | | `string`, `char` | `text` |
| `byte`, `sbyte`, `short` | `smallint` | | `Guid` | `uuid` |
| `int` | `integer` | | `DateTime`, `DateTimeOffset` | `timestamp with time zone` |
| `long` | `bigint` | | `DateOnly` | `date` |
| `float` | `real` | | `TimeOnly` | `time without time zone` |
| `double` | `double precision` | | `TimeSpan` | `interval` |
| `decimal` | `numeric` | | `byte[]` | `bytea` |

- `T[]`, other than `byte[]`, is the type of `T` followed by `[]`.
- A column with a `DatabaseType` (`jsonb`, a native enum) uses that name, quoted, with its schema if it
  has one. This rule comes before the table.
- The generated version column (`EntityShape.IsVersionGenerated`, `xmin`) is left out of the table.
- The type is that of the **provider** value: a converter's output, or an enum's stored form.
- Any other provider type is refused, `uint` outside `xmin` included.
- A column is `NOT NULL` unless its `ColumnDefinition.IsNullable` is true. Nothing is written for a
  nullable column. A column that a key-owning collection adds is `NOT NULL`, unless the child is a
  subtype of a class hierarchy: the other rows leave it out, so it is nullable, also when the key
  of another collection adds the same column and no entity maps it.

### 4. Keys, foreign keys and indexes

"Tenant" is the column of `TenantId(...)`. A tenant inside a composite identifier (ADR-0026) is an
ordinary key column, and nothing is added for it.

| Object | Columns |
|---|---|
| Primary key of an entity table | `[tenant,] <identifier columns in key order>` |
| Primary key of an element table | None: duplicates are legal in a bag |
| Primary key of a join table | `[tenant,] <owner key>, <target key>`, a shared column once |
| Foreign key to a tenant-owned target | `(tenant, <key columns>)` references `(tenant, <target key>)` |
| Foreign key to a global target | `(<key columns>)` references `(<target key>)`; no tenant |
| Index of a collection key | `[tenant,] <key columns>` of the child or element table |
| Second index of a join table | The columns of the foreign key to the target: `(tenant, <target key>)` to a tenant-owned target, `(<target key>)` to a global one (amended) |

- **Foreign keys come from** each many-to-one edge (`KeyOnly()` included), each key-owning collection,
  each element table, and both sides of a join table. An inverse collection adds only its index: the
  child's many-to-one already gives the foreign key.
- The tenant column in a foreign key is the one of the **referencing** table.
- **`MATCH SIMPLE`**, PostgreSQL's default, is kept and not written: a null reference beside a non-null
  tenant must pass. There is no `ON DELETE`, because Torpor orders its own deletes and a database
  cascade would remove rows the session still tracks.
- **The second index of a join table serves inverse loads and target deletes** (amended; decided by
  the owner on 2026-12-23, built). The delete of a global target looks up the join rows by the target
  key alone, because that foreign key has no tenant. An index that starts with the tenant column
  serves that lookup poorly: before PostgreSQL 18 only by reading the whole index, and from 18 by a
  skip scan whose cost grows with the number of tenants. There is no inverse load to lose: a global target has no inverse side to
  a tenant-owned owner, so this index serves only the delete. So a join table of a tenant-owned owner and a global target indexes
  `(<target key>)`. Every other join table keeps `[tenant,] <target key>`. The name of Decision 5
  follows the columns: `account_tags_tag_id_idx`, not `account_tags_tenant_id_tag_id_idx`.
- **An index is skipped** when its columns are, in order, the start of the table's primary key.
- An identical foreign key or index that two edges produce is written once.
- A many-to-one without a collection gets no index.
- ADR-0013 asks for these composite foreign keys (`docs/adr/0013-multi-tenancy.md:602-609`). It also
  allows a global id as the primary key; decision 2 above chooses one rule for every tenant table.

### 5. Names

| Object | Stem | Suffix |
|---|---|---|
| Primary key | `<table>` | `_pkey` |
| Foreign key | `<table>_<column>_<column>...` | `_fkey` |
| Index | `<table>_<column>_<column>...` | `_idx` |
| Enum check (unchanged, ADR-0021) | `<table>_<column>` | `_enum_check` |

- The table name has no schema. The columns are **all** the referencing or indexed columns in order,
  the tenant included: `lines_tenant_id_order_id_fkey`. PostgreSQL gives the same names when the SQL
  names nothing, so a generated and a hand-written schema agree up to 63 bytes.
- **Shortening.** If stem and suffix together are over 63 UTF-8 bytes, the name is: the stem cut at a
  character boundary to at most `63 - 9 - <suffix bytes>` bytes, then `_`, then eight lowercase hex
  digits of the FNV-1a hash of the **whole** stem, then the suffix. Example:
  `regional_distribution_storage_bins_tenant_id_regi_2146247b_fkey` (columns `tenant_id`,
  `regional_warehouse_id`).
- This is the `EnumConstraintName` rule of ADR-0021 with the suffix as a parameter. It is in
  `src/Shared/DerivedIdentifier.cs`, with `StableHash` beside it, and both projects compile it.

### 6. Refusals: loud, complete, never a guess

The method throws one `InvalidOperationException`. Its message starts with
`The schema creation script cannot be written (N problems):` (`1 problem`), then one line per problem,
`- ` and the text, in ordinal order:

| Problem | Message |
|---|---|
| Provider type with no default | `Column '{column}' of table '{table}' ('{entity}') stores '{type}', which has no default database type.` |
| No column definitions (a hand-written persistence, ADR-0029 Decision 3) | `Entity '{entity}' has no column definitions, so the column types of table '{table}' are unknown.` |
| Shared table, a column the script creates with another type or nullability | `Entities '{a}' and '{b}' map table '{table}' and disagree about column '{column}'.` |
| Shared table, another key | `Entities '{a}' and '{b}' map table '{table}' and disagree about its primary key.` |
| Shared table, a hierarchy's discriminator not mapped | `Entity '{entity}' maps table '{table}' of a class hierarchy and not its discriminator column '{column}', so it cannot insert a row. Map that column in the entity.` |
| Shared table, a required column that only a subtype collection's key is left to write | `Column '{column}' of table '{table}' is NOT NULL as '{entity}' maps it, and in the class hierarchy the '{subtype}' members of {owner}.{collection} write it but not every insert does, so an insert that leaves it out would fail. Make that member nullable.` |
| Tenant-owned owner, key-owning collection, global child | `The collection '{collection}' of tenant-owned '{owner}' needs a tenant column on table '{table}' of global '{child}' for its foreign key.` |
| Shared table, a column a key-owning collection adds has another type | `Column '{column}' of table '{table}' has one type for '{a}' and another for the key of a collection of '{b}'.` |
| A foreign key over two column types, in any reference, collection, element table or join table | `Column '{column}' of table '{table}' is '{type}' and column '{other}' of table '{target}' is '{other type}', so foreign key '{name}' cannot reference it: the script requires one type on both sides.` |
| A foreign key over a column the script does not create | `Column '{column}' of table '{table}' is in foreign key '{name}', and the script does not create it.` |
| A database type the script does not create | `Column '{column}' of table '{table}' has the database type '{type}'. The script creates only the types that the mappings register, and one other type refuses the whole script: generate it from a factory without the mapping that declares '{entity}' and the mappings that reference it, and write their tables by hand.` |
| An enum column, native or not, on a table no mapping uses | `The enum column '{column}' is on table '{table}', which no mapping uses.` |
| An enum column, native or not, that the script does not create on a mapped table | `The enum column '{column}' of table '{table}' is a column that the script does not create.` |
| A table without a schema, named like a relation of the catalog | `Table '{table}' has no schema and has the name of a relation of the database's catalog, which a statement finds first: give the table a schema.` |
| A native enum without a schema, named like a type of the catalog | `The enum type '{type}' has no schema and has the name of a type of the database's catalog, which its columns would get: name it with its schema, as in 'public.{type}'.` |
| A schema with a name the database keeps for itself (`pg_` and `information_schema` in PostgreSQL) | `Schema '{schema}' has a name that the database keeps for itself: name another.` |
| Two objects with one name | `{first} and {second} have the same name '{name}'.` where each is `table 'x'`, `index of table 'x'`, `enum type 'x'` and so on |
| One native enum type or enum check declared in two ways | The message `EnumDdl()` throws today (`EnumDdlPlan.AddOnce`) |
| A mapped schema, table, column, type or enum check name over 63 bytes | `The name '{name}' of {object} has {n} bytes; PostgreSQL keeps 63.` |

- A dialect without `ISchemaDdlDialect` is checked first and alone:
  `The dialect '{type}' cannot write a schema creation script.`
- **Names of the catalog** (found in review of slice 2). PostgreSQL searches `pg_catalog` first, so
  a name without a schema reaches the catalog's object, quoted or not. `CREATE TYPE "circle"` puts
  the type in `public`, and a column of `"circle"` is then the geometric type, with no error. A table
  `"pg_class"` is created in `public`, and a read of it answers from the catalog. Both are refused.
  The dialect answers: `ISchemaDdlDialect.IsCatalogTypeName` and `IsCatalogRelationName`.
  `IsBuiltInType` cannot: it says which types a script may use without creating them (`jsonb`), and
  `circle` is a type of the catalog that it may not. In PostgreSQL the types are those of
  `pg_catalog` in version 18, their array types, and every name that starts with `pg_`. So are
  `smallserial`, `serial`, `bigserial` and their aliases `serial2`, `serial4` and `serial8`, which are
  in no catalog: without a schema the parser makes such a column an integer with a sequence. The relations
  are the names that start with `pg_`. A table may have the name of a catalog type, such as `date`.
- **What shares names.** In one schema, tables, indexes and primary keys share names. Tables and enum
  types share names too (PostgreSQL gives every table a type of its own name), but an enum type may
  have the name of an index or of a primary key. In one table: foreign keys, checks and the primary
  key. Table `a_b` with column `c` and table `a` with column `b_c` give the same index name.
- A name without a schema and the same name in `public` are taken as two tables (or two types), though
  a default `search_path` makes them one. The script does not know the `search_path` it runs with.
- **Database types** (decided by the implementation in slice 2, confirmed by the owner on
  2026-12-22; owner decision 8).
  The script names the native enum types that are registered with `CREATE TYPE`, and the types the
  dialect accepts without creating (`ISchemaDdlDialect.IsBuiltInType`: `jsonb` in PostgreSQL), and
  no other. An extension type or a domain, which only a hand-written persistence can name, is refused.
  One such column refuses the whole script; the way out is a factory without that mapping and the
  ones that reference it. Schema validation still accepts it. An opt-in for external types is
  approved and not built.
- **One column type** is what two columns need, in a shared table or in a foreign key: the type the
  script would write, not the CLR type, so `string` and `char`, or `short` and `byte`, agree. The
  script requires one type even where PostgreSQL takes two, such as `integer` and `bigint`. A column
  reported for having two types is not reported again by its foreign keys.
- Mapped names are refused, not shortened: validation compares them as written.
- A `NOT NULL` column that only one entity of a shared table maps is **not** a problem. It stays
  `NOT NULL`, as validation expects (`SchemaComparer.CompareColumn`). Two
  exceptions, both in the table of a class hierarchy, are refused: an entity that does not map the
  discriminator, which is required and has no default, also when that entity is only read
  (*confirmed by the owner on 2026-12-23*), and a mapped
  `NOT NULL` column that is also the key of a collection of a subtype,
  which the other rows are inserted without. Validation reports the second one too, unless the
  column has a default.
- Validation keeps accepting what the script refuses, with the one exception above: since #101 it
  also reports that column when the database requires it and has no default, so a database that
  passed before can now fail at start-up. It takes the first definition of a shared
  column (`ExpectedTable.Add`), and that must not change.

### 7. Order, determinism and safety

- **Order of statements:**
  1. `CREATE SCHEMA IF NOT EXISTS`, for each schema a mapping names
     (`CompiledCatalog.NamedSchemas()`) that
     the dialect does not have built in (below);
  2. `CREATE TYPE ... AS ENUM`;
  3. `CREATE TABLE`, with its columns and then `CONSTRAINT ... PRIMARY KEY`;
  4. `ALTER TABLE ... ADD CONSTRAINT` for enum checks;
  5. `ALTER TABLE ... ADD CONSTRAINT ... FOREIGN KEY`;
  6. `CREATE INDEX`.
- **Sort inside each group:** schema (none first), then table, then object name, all ordinal. Columns:
  the entity's mapping order, then the columns a key-owning collection adds, in key order. Element
  table: owner key, tenant, element columns. Join table (ADR-0035): owner key, target key, tenant, a
  shared column once; its primary key has the tenant first. In a shared table, the entities are taken in ordinal order
  of their full names, and each adds the columns not yet there.
- **Why not catalog order:** an entity's slot is a process-wide counter
  (`src/Torpor/Sessions/EntitySlot.cs:17`), so it depends on which type was used first. The text also
  has no date and no version.
- **Circular foreign keys.** A cycle between entity **types** is refused (TORP0031), but entities that
  share tables can still give a cycle between tables; the order above handles it. A tree maps
  `parent_id` as a plain field, so **the script has no foreign key for it**. The user adds it.
- **Quoting:** every identifier goes through `ISqlDialect.QuoteIdentifier`.
- **Nothing destructive.** Tables use plain `CREATE TABLE`: on a database that has the table, the script
  must stop, not skip it. Only `CREATE SCHEMA` uses `IF NOT EXISTS`, because schemas are often shared.
- **No `CREATE SCHEMA` for `public`** (amended; decided by the owner on 2026-12-23, built). PostgreSQL
  asks for `CREATE` on the database even when the schema exists, so the statement failed for a role
  without it, and PostgreSQL creates `public` in every new database. Tables and types mapped to
  `public` keep the `"public".` prefix. In a database whose `public` schema was dropped, the first
  statement that creates an object in it fails (`3F000`, `schema "public" does not exist`). The rule
  is the dialect's, not the plan's: `ISchemaDdlDialect.IsBuiltInSchema(string name)`, true in
  PostgreSQL for `public` alone, compared ordinally (`"Public"` is another schema). The new
  public member was confirmed by the owner on 2026-12-23.
- **Schema per tenant:** the names are unqualified, so the runner sets `search_path` first. Running it
  on a Torpor tenant route fails, as ADR-0013 warns (`docs/adr/0013-multi-tenancy.md:85-87`).

The sample's `order_lines` gives exactly:

```sql
CREATE TABLE "order_lines" (
    "id" uuid NOT NULL,
    "description" text NOT NULL,
    "quantity" integer NOT NULL,
    "order_id" uuid NOT NULL,
    CONSTRAINT "order_lines_pkey" PRIMARY KEY ("id")
);
ALTER TABLE "order_lines" ADD CONSTRAINT "order_lines_order_id_fkey" FOREIGN KEY ("order_id") REFERENCES "orders" ("id");
CREATE INDEX "order_lines_order_id_idx" ON "order_lines" ("order_id");
```

### 8. Where the code lives

- `Torpor.Sql.Schema`: `ExpectedTable` gains `PrimaryKey`, `ForeignKeys` and `Indexes`, built by
  `CompiledCatalog.ExpectedTables()`, so validation and script read **one** model. The refusals and
  `SchemaCreationScript` are here too; the naming rule is in `src/Shared` (Decision 5).
- `Torpor.Sql.Syntax`: `CreateSchemaStatement`, `CreateTableStatement`, `AddForeignKeyStatement` and
  `CreateIndexStatement`, written by an optional `ISchemaDdlDialect`. It has one `Write` per node and
  `string? DefaultTypeOf(Type providerType)`, `bool IsBuiltInType(DatabaseTypeName type)`,
  `bool IsCatalogTypeName(string name)`, `bool IsCatalogRelationName(string name)`,
  `bool IsReservedSchemaName(string name)` and `bool IsBuiltInSchema(string name)` (Decision 7).
  Adding the last one breaks a dialect written outside Torpor against the alpha packages: it has to
  implement it. The interface has one implementation and is not settled:
  a second dialect may split the judging of names from the writing. It is
  separate from `ISqlDialect` for the reason `IJsonSqlDialect` is
  (`src/Torpor/Sql/Syntax/IJsonSqlDialect.cs:27`): other dialects still compile. `PostgreSqlDialect`
  implements it.
- No reflection and no runtime code generation. Nothing runs on a session path.

### 9. Use

The recommended use is a test that keeps `schema.sql` current, or a few lines in `Program.cs`, which
also work in a Native AOT binary:

```csharp
if (args is ["schema"])
{
    Console.Write(factory.GenerateSchemaCreationScript());
    return;
}
```

## NHibernate comparison and deviations

| NHibernate 5.7.1 | Torpor | Reason |
|---|---|---|
| `SchemaExport` can execute, and `Create` drops first | Text only, no drop | Correctness: Torpor runs no DDL |
| `hbm2ddl.auto` acts when the factory is built | No such option | Correctness: building a factory sends nothing |
| `GenerateSchemaCreationScript(dialect)` on `Configuration`, returns `string[]` | On `SessionFactory`, returns typed statements | Torpor has no `Configuration`; the factory knows the dialect |
| Foreign key names start with `FK_` by default | PostgreSQL's own names | Same names as unnamed, hand-written SQL |
| `Length`, `Unique`, `Index`, `Check`, `Default`, `SqlType` on the column mapper | Not in the DSL | Scope: owner decision 6 |

## Alternatives rejected

- **An MSBuild target or a `dotnet` tool.** Both must load the user's assembly and find its `internal`
  `TorporMappings` by reflection. A tool can be added later over the same method.
- **Emitting the script from the generator.** It sees one compilation and knows no dialect.
- **An additive diff** (only `ADD COLUMN` and `CREATE TABLE`). This is `SchemaUpdate`. Adding a
  `NOT NULL` column to a table with rows needs a value that only a person knows.

## Slices

1. **One schema model and the names (built).** `ExpectedTable` gains the keys and indexes of Decision 4 for
   entity and element tables; the naming rule of Decision 5 moves to `src/Shared`. No public API and no
   new exception. *Exit:*
   - every existing validation test passes unchanged, and so does every enum constraint name;
   - names at 63 and 64 bytes, with a multi-byte character at the cut, for the three new suffixes;
   - the model of a tenant and a global entity, a composite key, a key-owning and an inverse collection,
     an element table, a shared table, and an index skipped because the primary key starts with it.

   *As built:*
   - `ExpectedTable` holds `PrimaryKey`, `ForeignKeys` and `Indexes` and names them;
     `Torpor.Sessions.Schema.ImpliedKeysAndIndexes` fills them from the compiled mappings, so `Torpor.Sql.Schema` keeps
     not knowing the session. It runs inside `ExpectedTables()`, which only validation and the
     create script call: building a factory does none of this work.
   - The naming rule is `src/Shared/DerivedIdentifier.cs`, with `StableHash` beside it.
   - Entities that share a table and declare different keys: the model keeps the key of the first
     entity by ordinal full name. Slice 2 refuses the mapping (Decision 6).
   - A key-owning collection of a global child of a tenant-owned owner gets its index and no foreign
     key. Slice 2 refuses it.
   - The root of a class hierarchy gets its primary key, foreign keys and indexes; only the subclass
     models are skipped. A reference, a collection or an element collection that names a subtype, or
     is declared on one (ADR-0034, Slice 5), gets no foreign key and no index until slice 3 resolves
     it to the root's table.
2. **The script (built).** Decisions 2, 3, 6 and 7. *Exit:* golden text for the sample, and tests 1 to 7
   below. A class hierarchy was refused until slice 3.

   *As built:*
   - `EnumDdl()` now lists the types without a schema first, then by schema and name, where it
     ordered them by their printed name. A user's snapshot of it can change.
   - `ExpectedTable` records as data every declaration of every column, every declared primary key, and a
     key-owning collection it cannot hold a foreign key for. Validation
     still takes the first declaration. `Torpor.Sql.Schema` reads that data: `SchemaRefusals` writes
     the messages and `SchemaCreationPlan` orders the statements.
   - `CompiledCatalog.Compile` now refuses a many-to-one that names another number of columns than
     its target's key, as it does for collections and element tables. The generator refuses it at
     build time; this guards a hand-built catalog.
   - What Decision 6 and 7 left open:
     - the dialect message names the dialect type without its namespace;
     - the object in a name message is `schema 's'`, `table 't'`, `column of table 't'`, `type 'x'`,
       `enum type 'x'`, or `primary key of`, `foreign key of`, `index of` or `check of table 't'`;
       with three or more objects of one name, each is reported against the first;
     - the columns that entities map themselves, those the script creates, are compared with each
       other; a column that a collection adds is compared by type alone with the column of that
       name, mapped or added, since the script writes one type for it;
     - an array of a nullable type has the column type of the array of that type;
     - the 63-byte limit, the shared names and the messages that name PostgreSQL are in the core
       (`ScriptedNames`), not behind `ISchemaDdlDialect`: a second dialect has to move them, with the
       limit of `src/Shared/DerivedIdentifier.cs`, which the generator compiles too, and the
       `public` schema that a message of `SchemaRefusals` suggests;
     - a column is left out when any entity of its table says the database generates it;
     - columns that key-owning collections add are ordered by the owner's full name;
     - a column with a named database type needs no default. A native enum type is created only
       when its enum column is registered, as generated registries do; a catalog that omits it is
       refused (Decision 6);
     - `ISchemaDdlDialect` was validated with PostgreSQL only. A second dialect needs the 63-byte
       rule moved out of `ScriptedNames`, `DefaultTypeOf` may need to know whether a column is part
       of a key, and SQLite has no `ALTER TABLE ... ADD CONSTRAINT`.
   - Test 1's "all scenario mappings" left out the class hierarchies until slice 3. Under Native AOT
     the tests run in CI only.
3. **Inheritance and join tables (built).** *Exit:* tests 1 and 2 with a hierarchy and a join table, a subtype
   reference, and a key-owning collection on a subtype, whose key column must be nullable.

   *As built, hierarchies:*
   - A hierarchy is the one table of its root: the columns up to the discriminator keep their
     nullability, the discriminator is `NOT NULL`, those after it are nullable, and it holds the
     foreign keys, indexes and element tables of every type's associations.
   - A reference to a subtype is a foreign key to the hierarchy's primary key. PostgreSQL does not
     check the discriminator of the referenced row.
   - The column a key-owning collection adds for a child that is a subtype is nullable. A collection
     that a subtype declares adds a `NOT NULL` column to a flat child, as any owner does.
   - No `CHECK` ties the discriminator to the columns of its type (ADR-0034, §4).
   - The table assembly moved from `CompiledCatalog` to `Torpor.Sessions.Schema.MappedTables`, and
     the refusals are split by what they judge.
   - A table of a hierarchy that another entity maps without the discriminator column is refused:
     that entity could not insert a row. It is refused also when the entity is only read.
     Confirmed by the owner on 2026-12-23.
   - A shared key column must have one database type as well as one provider type (TORP0114), so the
     generator refuses what the script refused: a native enum on one side and text on the other.
     Enum type names are compared as written. Decided by the implementation, not confirmed.
   - Round trip: all mappings of `Torpor.Npgsql.Scenarios`, hierarchies included, script and
     validate. A scenario pins the columns and keys of a generated hierarchy, and saves and reads it.

   *As built, join tables (with ADR-0035 slice 4):*
   - Each owning many-to-many is one table, with the primary key, the two foreign keys and the second
     index of Decision 4; the inverse side adds nothing. The refusal of Decision 6 for a
     many-to-many, and its message, are gone.
   - The foreign keys and the index take the names of Decision 5 from all their columns, the tenant
     included when they have it (Decision 4).
   - `GenerateSchemaCreationScript()` still refuses what the other rules refuse, in a join table as
     in any other: a column over 63 bytes, a name two objects share, a type it does not create.
   - A many-to-many with a type of a class hierarchy was refused when this slice was built.
     ADR-0035 slice 3 lifted it: the join table's foreign key references the hierarchy's table, for
     an owner and for a target.
4. **Guide (built).** `docs/guide/migrations.md` shows the snapshot test, what to edit by hand (the last column
   of the table in Context), the `23502` and `23503` cases, and recipes for Flyway, DbUp and Atlas.
   `docs/specification.md:409` and ADR-0029 are updated. *Exit:* each recipe we print was run once.

   *As built:*
   - The snapshot test is `tests/Torpor.Samples.Tests/Schema/OrderingSchemaSnapshotTests.cs`, and the
     script it pins is `samples/Ordering/Ordering.Persistence/Schema/schema.sql`. It covers the
     mappings of the persistence assembly, not the `order_notes` mapping of the app.
   - The `23502` fix the guide gives is a column default. Dropping the `NOT NULL` makes validation
     report `ColumnAllowsNull`.
   - Without join tables, the `23503` case the guide gives is a delete of a row that another row
     references. The join rows of Decision 4 came later, with the join tables (#94).
   - A many-to-many collection was refused (Decision 6) when the guide was written. Since join
     tables are created, the guide says what the script writes for one, and that a linked row cannot
     be deleted while its link is there.
   - The recipes were run on 2026-12-23 against PostgreSQL 18.7, from the text of the guide: Flyway
     Community 13.15.0, `dbup-postgresql` 7.0.1 on .NET SDK 11.0.100, and Atlas 1.4.8 without a
     login. None is a dependency of the repository, so CI does not run them.
   - The Atlas recipe gives it a schema directory (the script, then what is added by hand) as the
     desired state, so Atlas drafts each `ALTER` and a person reviews it. A rename came out as a drop
     and an add; the guide replaces it with `RENAME COLUMN` and `atlas migrate hash`.
   - The Atlas variant for mappings that name schemas, without `search_path` in either URL, was run
     once on a script with `CREATE SCHEMA` and an enum type in that schema.
   - A table written by hand belongs in the Atlas desired state: on 2026-12-23, Atlas 1.4.8 drafted
     `DROP TABLE` for a table that only a migration created, and no change once a file of the desired
     state held it.
   - The guide says that a named schema other than `public` needs `CREATE` on the database (`42501`
     without it, on PostgreSQL 18), what to do without that privilege, and what happens in a database
     without `public` (Decision 7).

**Conflicts.** ADR-0035 slice 4 (#94) adds join tables to `CompiledCatalog.ExpectedTables()`, and
ADR-0034 slice 5 (#93) changes the same class. Merge slice 1 before them, or rebase it after.

## Test plan

1. **Round trip.** Run the script on an empty database, then `ValidateSchemaAsync`: no findings. Cases:
   the sample, all scenario mappings, one table with every type of Decision 3 and an array, a
   schema-qualified table, a schema-per-tenant route. JIT and Native AOT.
2. **Catalog check.** Validation does not compare primary keys, foreign keys or indexes (ADR-0029,
   Decision 9), so test 1 passes for a script without them. For the sample and one tenant model with a
   collection, an element table and a long name, read `pg_constraint` (`contype` `p` and `f`, with
   `pg_get_constraintdef`) and `pg_index` (with `pg_get_indexdef`). Compare names, columns, order and
   targets with a list written by hand.
3. **Determinism.** Two **processes** that first use the entity types in opposite orders give the same
   bytes, with a shared table. Two orders in one process prove nothing: a slot is fixed at first use.
   Touch the types from a method that is not inlined, or the JIT can fix the slots earlier.
4. **Refusals.** One test per message of Decision 6, and one with several problems in one message.
5. **Shared table.** The column that one entity leaves out is `NOT NULL`, and an entity that references
   another entity of the same table gets a foreign key to that table.
6. **Behaviour.** Some existing scenarios (references, cascades, element collections, tenancy) run on the
   generated schema instead of their own SQL.
7. **Mutations.** Remove the sort, the tenant prefix, the `xmin` rule or the shortening: a test fails.

## Consequences

- Each new mapping feature must also say what it adds to the script. This is the real long-term cost.
- One unusual converter blocks the whole script (Decision 6). If a user meets it, `SqlType`,
  NHibernate's name, is the first DSL option to add, then `Unique`.
