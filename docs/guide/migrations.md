# Migrations and the database schema

**Torpor runs no DDL.** It creates no table, column, index, enum type or constraint, and never
alters one. The schema belongs to the application and its migration tool. Torpor gives you the
text of what it can derive (a [create script](#a-create-script-for-an-empty-schema), and the enum
types and constraints on their own) and a check that the database matches the mappings.

## What a mapping expects of a table

Write the tables to match the mappings. The defaults:

- **Column names** are the snake_case of the member name (`_placedAt` is `placed_at`), a
  component's columns are `<member>_<field>` (`total_amount`, `total_currency`), and a reference's
  foreign key is `<member>_id` (`customer_id`). `.Column(...)` overrides any of them. Torpor quotes
  every name, so case matters.
- **Nullability** follows the member: `string?` and `DateTimeOffset?` are `NULL`, `string` and
  `int` are `NOT NULL`.
- **Types** follow the type exchanged with the driver: the converter's provider type for a value
  object (`Guid` is `uuid`, `string` is `text`, `decimal` is `numeric`), `integer` for an `int`
  version, `uuid` for the tenant, `jsonb` for a document. `xmin` needs no column.
- **Enums**: `smallint`, `integer` or `bigint` for integer storage (by the enum's underlying
  type), `text` for `AsString`, the named type for `AsNativeEnum`.
- **Keys**: the primary key is the identifier's columns. Index the foreign key a collection loads
  by; Torpor uses no index itself, but every lazy load and cascade filters on it. The table of an
  [element collection](mapping.md#element-collections-values-in-a-child-table) has no primary key.

The sample's schema shows most of them; here are its `orders` and `order_lines` tables and their
index (the sample's hand-written script also creates `customers` and `order_notes`, adds
`customer_id` to an older `orders` table, and adds the enum check constraint of `Order.Status`):

```sql
-- samples/Ordering/Ordering.Persistence/Schema/orders.postgresql.sql
CREATE TABLE IF NOT EXISTS orders (
    id uuid PRIMARY KEY,
    number text NOT NULL,
    status text NOT NULL,
    notes text NULL,
    placed_at timestamp with time zone NULL,
    version integer NOT NULL,
    total_amount numeric NOT NULL,
    total_currency text NOT NULL,
    customer_id uuid NULL REFERENCES customers (id)
);

CREATE TABLE IF NOT EXISTS order_lines (
    id uuid PRIMARY KEY,
    description text NOT NULL,
    quantity integer NOT NULL,
    order_id uuid NOT NULL REFERENCES orders (id)
);

-- ...
-- The lazy load of Order.Lines and the delete and orphan cascades filter by it.
CREATE INDEX IF NOT EXISTS order_lines_order_id_idx ON order_lines (order_id);
```

The sample embeds this script and runs it at start-up, which suits a demo. In production, put the
same statements in your migrations.

Foreign keys are optional to Torpor: the flush orders its writes by the mappings' references, with
or without them.

## A create script for an empty schema

`factory.GenerateSchemaCreationScript()`, NHibernate's name, returns the script that creates what
the mappings need in an empty schema
([ADR-0040](../adr/0040-schema-ddl-generation.md)): schemas, native enum types, tables with their
primary keys, enum check constraints, foreign keys and the indexes of collection keys. It opens no
connection, and Torpor runs none of it. `ToString()` is the whole text, the same on every run and
machine; `Statements` lists it statement by statement.

```csharp
if (args is ["schema"])
{
    Console.Write(factory.GenerateSchemaCreationScript());
    return;
}
```

- It says only what the mappings say: `text` and `numeric` without a limit, no unique constraint,
  default or query index. [Add those in your migrations](#what-to-add-by-hand).
- It uses plain `CREATE TABLE`, so it stops on a database that already has a table. It does not
  change an existing schema.
- What it cannot say it refuses, with one `InvalidOperationException` that lists every problem.
- A [many-to-many collection](mapping.md) gets its
  join table from the owning side; the `.Inverse` side adds nothing. The primary key is the owner key
  and the target key, a shared column once, with a foreign key to each side and a second index on the
  columns of the foreign key to the target. When the owner has a `TenantId`, the tenant column comes
  first in the primary key. A foreign key includes the tenant column when the entity it references has
  a `TenantId`, and leaves it out when that entity is global; so does the second index, which serves
  the delete of a target.
- A class hierarchy gets one table. The discriminator is `NOT NULL`, the columns of subtypes are
  nullable, and the table holds the foreign keys and indexes of every type. A reference to a subtype
  is a foreign key to that table, so the database does not check the type of the row. An entity that
  shares the table without mapping the discriminator is refused, also when the application only reads
  it, because it could not insert a row. So is a required column that another entity maps and that is the key of a collection of a subtype:
  the other rows are inserted without it. Make that member nullable; a database default
  does not lift the refusal.
- A name without a schema that PostgreSQL reads as one of its own is refused: a native enum named
  like a built-in type (`date`, `circle`, `money`, and `serial`, which would become an integer column), or a type or table whose name starts with `pg_`.
  Give it a schema, as in `AsNativeEnum("public.circle")`. A schema whose name starts with `pg_`, or is
  `information_schema`, is refused too.
- Two entities that share a table and do not map the same columns still get one table. A required
  column that only one of them maps is `NOT NULL`, so an insert through the other fails with `23502`
  until you give the column a default. Validation does not report it
  ([two errors to expect](#two-errors-to-expect)).
- It creates the native enum types that the mappings register, and no other type. One column of an
  extension type or a domain refuses the whole script. Generate it from a factory without that
  mapping and the mappings that reference it, and write their tables by hand.
- With a schema per tenant the names are unqualified: set `search_path` before running it.
- A mapping that names a schema other than `public` adds `CREATE SCHEMA IF NOT EXISTS`, such as
  `CREATE SCHEMA IF NOT EXISTS "billing"`. PostgreSQL asks for the `CREATE` privilege on the database
  for it, even when the schema exists, and otherwise fails with `42501`. Without that privilege,
  remove the line from the copy you run, if the schema exists, or have it granted:
  `GRANT CREATE ON DATABASE shop TO app_owner`.
- The script never creates `public`, which every new PostgreSQL database has. Tables and types mapped
  to it are still written as `"public"."orders"`, and the role needs `CREATE` on that schema. In a
  database whose `public` schema was dropped, the first statement that creates an object in it, such
  as a `CREATE TABLE`, fails with `3F000`: `schema "public" does not exist`. Create the schema first.
- A table mapped without a schema and one of the same name mapped in `public` are taken as two
  tables, though a default `search_path` makes them one. Name the schema the same way everywhere.

### Keep the script in a test

Commit the script as `schema.sql` and compare it with a new one in a test. A mapping change then
shows in review as a diff of that file, and a person writes the migration next to it.

```csharp
// tests/Torpor.Samples.Tests/Schema/OrderingSchemaSnapshotTests.cs
// Writing the script opens no connection, so this data source never connects.
await using var dataSource = NpgsqlDataSource.Create("Host=localhost");

var factory = SessionFactory.Create(
    NpgsqlProvider.Create(dataSource),
    OrderingMappings.AddTo
);

var script = factory.GenerateSchemaCreationScript().ToString();
var received = Path.Combine(AppContext.BaseDirectory, "schema.received.sql");

await File.WriteAllTextAsync(received, script);

var committed = await File.ReadAllTextAsync(
    Path.Combine(AppContext.BaseDirectory, "schema.sql")
);

await Assert
    .That(script)
    .IsEqualTo(committed)
    .Because(
        $"the new script is in {received}: copy it over samples/Ordering/Ordering.Persistence/Schema/schema.sql"
    );
```

The test project copies the committed file next to the test binary:

```xml
<!-- tests/Torpor.Samples.Tests/Torpor.Samples.Tests.csproj -->
<None
  Include="..\..\samples\Ordering\Ordering.Persistence\Schema\schema.sql"
  Link="schema.sql"
  CopyToOutputDirectory="PreserveNewest"
/>
```

- The script always has line feeds. If Git converts line endings on a machine, keep this file as it
  is with a line in `.gitattributes`, such as `schema.sql text eol=lf` (with the file's path).
- For the first version, run the test with an empty `schema.sql`, then copy the received file over
  it.
- `schema.sql` is what the mappings say. Do not edit it: your own changes go in the migrations.

### What to add by hand

| The script writes | You add, if you want it |
|---|---|
| `text` and `numeric` without a limit | Lengths, precision and scale |
| No unique constraints, defaults or checks (other than for enums) | All of them. Torpor needs no default, except in [a shared table](#two-errors-to-expect); a migration may ([step 2](#using-a-migration-tool)) |
| Indexes for collection keys only | Query indexes, and GIN indexes on `jsonb` |
| A column for a key mapped as a plain field, such as `parent_id` of a tree | Its foreign key |
| A column for a tenant mapped as a plain field | The tenant in keys, and row-level security policies |

Put these in your migrations. With Flyway or DbUp, edit the copy of the script before its first
run, or add a later migration. With Atlas, see [its recipe](#atlas).

The same holds for a table you write by hand, such as one with a column of an extension type. With
Atlas it goes in `desired/2_by_hand.sql`, not only in a migration: the desired state is all Atlas
compares your migrations with, so it drafts a `DROP TABLE` for a table that is missing there.

### Two errors to expect

**`23502`, a null value in a `NOT NULL` column.** Two entities share one table, and only one of
them maps a column that is not nullable. The script writes it `NOT NULL`, because the entity that
maps it expects that. An insert through the other entity leaves the column out and fails. Give the
column a default in your migration:

```sql
ALTER TABLE "documents" ALTER COLUMN "total" SET DEFAULT 0;
```

Do not drop the `NOT NULL` instead: [schema validation](#schema-validation) then reports the column
for the entity that maps it. With Atlas, put this default in `desired/2_by_hand.sql`, or its next
migration removes it.

**`23503`, a foreign key violation.** No foreign key has `ON DELETE`, so deleting a row that another
row still references fails. In the sample, that is deleting a customer that still has orders. Delete
those rows, or clear their reference, in the same session before the delete. You can instead add
`ON DELETE` in your migration (with Atlas, in `desired/`, like the default above), but the session
does not see what the database then changes or removes.

The foreign keys of a join table have no `ON DELETE` either, so a row that a join row links cannot be
deleted while the link is there, and Torpor
[does not write join rows yet](mapping.md#many-to-many-collections-loaded-not-written-yet). Remove the
links with native SQL (`CreateSQLQuery` and `ExecuteUpdate`) in the transaction that deletes the row,
or add `ON DELETE CASCADE`, in a migration by hand (with Atlas, in `desired/`), to the join table's
foreign key that references the deleted row's table. Either way, an `ISession` still refuses to delete
the owning side of a many-to-many: delete that row with an `IStatelessSession` or native SQL.

## Enum types and check constraints

For every enum column the mappings know the accepted values, so Torpor can write the DDL that keeps
the column to them ([ADR-0021](../adr/0021-enum-mappings.md), Decision 9). It never runs it.

- `factory.EnumDdl()` returns the statements for the factory's dialect. The types come first, those
  without a schema before the others, then by schema and name; the check constraints follow.
- `EnumDdlScript.For(catalog.EnumColumns, dialect)` returns the same without a factory, and without
  a database: register the mappings into a `MappingCatalog` and pass its `EnumColumns`.

```csharp
// tests/Torpor.Npgsql.Scenarios/Enums/EnumSchema.cs
/// <summary>The DDL the appointment mappings expose, read from a catalog with no database.</summary>
public static EnumDdlStatement[] Ddl()
{
    var catalog = new MappingCatalog();

    AppointmentMappings.AddTo(catalog);

    return [.. EnumDdlScript.For(catalog.EnumColumns, PostgreSqlDialect.Instance)];
}
```

The statements come types first, then constraints, each once, in a stable order. Each has its
`Sql`; a `CreateEnumTypeDdl` also has the `Type`, an `AddEnumConstraintDdl` the `Table` and the
`ConstraintName`:

| Storage | Statement |
|---|---|
| `AsString` | `ALTER TABLE "shop"."orders" ADD CONSTRAINT "orders_status_enum_check" CHECK ("status" IN ('Draft', 'Placed'))` |
| integer | `ALTER TABLE "orders" ADD CONSTRAINT "orders_kind_enum_check" CHECK ("kind" IN (0, 1, 2))` |
| `[Flags]` integer | `ALTER TABLE "users" ADD CONSTRAINT "users_permissions_enum_check" CHECK (("permissions" & ~7) = 0)` |
| `AsNativeEnum` | `CREATE TYPE "billing"."order_status" AS ENUM ('Draft', 'Placed')`, and no constraint |

(The statements are those `tests/Torpor.Tests/Sql/Enums/EnumDdlTests.cs` pins, which gives the
constraint names by hand. The names shown are the ones the generator gives a mapping:
`<table>_<column>_enum_check`, shortened with a hash past 63 bytes
(`src/Shared/DerivedIdentifier.cs`).)

The scenarios apply it as a migration would:

```csharp
// tests/Torpor.Npgsql.Scenarios/Enums/EnumSchema.cs
foreach (var type in ddl.OfType<CreateEnumTypeDdl>())
{
    await Run(dataSource, type.Sql);
}
```

- The DDL creates; it does not evolve. Adding a member later is a migration of its own:
  `ALTER TYPE ... ADD VALUE` for a native enum; `DROP CONSTRAINT` then `ADD CONSTRAINT` (the name is
  `ConstraintName`) for a text or integer column.
- Npgsql learns the native types that exist when a data source first connects. Create native enum
  types before the application's data source first connects.
- A nullable enum column gets the same constraint: `CHECK` passes on NULL.

## Using a migration tool

The create script is the first migration. After that, each mapping change needs a migration of its
own:

1. The test above fails, and the diff of `schema.sql` shows what changed.
2. Write the `ALTER` statements in a new migration. The script never changes an existing table. When
   an enum gains a member, this is `ALTER TYPE ... ADD VALUE` for a native enum, and `DROP
   CONSTRAINT` then `ADD CONSTRAINT` for a text or integer column. A new `NOT NULL` column needs a
   default, or PostgreSQL refuses it on a table that has rows (`23502`). Without a default that
   fits, add the column as nullable, fill it, then `SET NOT NULL`.
3. Run the migrations before the application starts, then check the database with
   [schema validation](#schema-validation).

The recipes below start from `schema.sql` in the current folder and an empty PostgreSQL database
`shop` on `localhost:5432`, user and password `shop`. Unlike the other snippets of this guide, they
are not part of the build. Each was run once on 2026-12-23 against PostgreSQL 18.7, with the
versions it names. Tools change: see their documentation for current options. Keep real passwords
out of commands and files.

### Flyway

Run with [Flyway](https://documentation.red-gate.com/flyway) Community 13.15.0, installed as the
`flyway` command.

```sh
mkdir -p db/migration
cp schema.sql db/migration/V1__create_schema.sql
flyway -url=jdbc:postgresql://localhost:5432/shop -user=shop -password=shop \
  -locations=filesystem:db/migration migrate
```

A later change is the next file, `V2__<description>.sql`:

```sh
echo 'CREATE UNIQUE INDEX "orders_number_key" ON "orders" ("number");' \
  > db/migration/V2__unique_order_number.sql
flyway -url=jdbc:postgresql://localhost:5432/shop -user=shop -password=shop \
  -locations=filesystem:db/migration migrate
```

### DbUp

Run with [DbUp](https://dbup.readthedocs.io) (`dbup-postgresql` 7.0.1) and the .NET SDK 11. DbUp is
a library, so the migrations are a small console application of yours:

```sh
dotnet new console -n Migrations
cd Migrations
dotnet add package dbup-postgresql --version 7.0.1
mkdir Scripts
cp ../schema.sql Scripts/0001_create_schema.sql
```

Its `Program.cs`:

```csharp
using System;
using DbUp;

var result = DeployChanges
    .To.PostgresqlDatabase(args[0])
    .WithScriptsFromFileSystem("Scripts")
    .WithTransactionPerScript()
    .LogToConsole()
    .Build()
    .PerformUpgrade();

return result.Successful ? 0 : 1;
```

Run it from the `Migrations` folder:

```sh
dotnet run -- "Host=localhost;Port=5432;Database=shop;Username=shop;Password=shop"
```

A later change is the next file, `Scripts/0002_<description>.sql`, and the same command. DbUp reads
`$name$` in a script as a variable: in what you add, write `$$` rather than a tagged dollar quote
such as `$body$`, which DbUp refuses.

### Atlas

Run with [Atlas](https://atlasgo.io) 1.4.8, the official binary without a login, and Docker, which
Atlas uses for a temporary database.

Atlas compares the schema you want with the one your migrations give, and writes the difference.
The schema you want is a folder of SQL files, read in name order: the script, then what you add by
hand.

```sh
mkdir desired
cp schema.sql desired/1_mappings.sql
atlas migrate diff create_schema --dir "file://migrations" --to "file://desired" \
  --dev-url "docker://postgres/18/dev?search_path=public"
atlas migrate apply --dir "file://migrations" \
  --url "postgres://shop:shop@localhost:5432/shop?search_path=public&sslmode=disable"
```

What you add by hand goes in a second file, so a new script does not lose it:

```sh
echo 'CREATE UNIQUE INDEX "orders_number_key" ON "orders" ("number");' >> desired/2_by_hand.sql
atlas migrate diff unique_order_number --dir "file://migrations" --to "file://desired" \
  --dev-url "docker://postgres/18/dev?search_path=public"
atlas migrate apply --dir "file://migrations" \
  --url "postgres://shop:shop@localhost:5432/shop?search_path=public&sslmode=disable"
```

After a mapping change, copy the new `schema.sql` over `desired/1_mappings.sql` and run the same two
commands with a new name. Read the migration before you apply it, and check a new `NOT NULL` column,
as step 2 above says: a default you want to keep also goes in `desired/2_by_hand.sql`, or a later
migration removes it. Atlas compares two schemas, so it cannot know that a column was renamed: it
writes a drop and an add, which loses the data. For a rename, replace those two in the new migration
file with one statement, such as this one for a column `notes` that the mappings now call `remarks`:

```sql
ALTER TABLE "orders" RENAME COLUMN "notes" TO "remarks";
```

After any edit of a migration file, record it, or Atlas refuses the folder, then apply:

```sh
atlas migrate hash --dir "file://migrations"
atlas migrate apply --dir "file://migrations" \
  --url "postgres://shop:shop@localhost:5432/shop?search_path=public&sslmode=disable"
```

`search_path=public` limits Atlas to the `public` schema. If your mappings name schemas, leave
`search_path` out of both URLs.

## Schema validation

`factory.ValidateSchemaAsync()` compares every mapping with the database at once, like NHibernate's
`hbm2ddl validate` ([ADR-0029](../adr/0029-schema-validation.md),
[specification §4.5](../specification.md#45-schema-validation)). It returns when everything
matches, and otherwise throws one `SchemaValidationException` that lists every mismatch:

```csharp
// tests/Torpor.Npgsql.Scenarios/SchemaValidation/SchemaValidationScenarios.cs
var exception = await Assert
    .That(() => Factory(schema.Provider).ValidateSchemaAsync())
    .Throws<SchemaValidationException>();

await Assert.That(Described(exception!.Mismatches)).IsEqualTo(Described(BrokenMismatches));
await Assert.That(exception.Message).Contains("(13 mismatches)");
```

Under `TenantIsolation.Database` the factory's own provider is only the template: validate each
route with `ValidateSchemaAsync(tenant)`. The call without a tenant is refused:

```csharp
// tests/Torpor.Npgsql.Scenarios/SchemaValidation/SchemaValidationScenarios.cs
var factory = SessionFactory.Create(
    NpgsqlProvider.Create(database.DataSource),
    SchemaValidationMappings.AddTo,
    TenantIsolation.Database(new Routes(routes))
);

await factory.ValidateSchemaAsync(good);

var exception = await Assert
    .That(() => factory.ValidateSchemaAsync(bad))
    .Throws<SchemaValidationException>();

await Assert.That(Described(exception!.Mismatches)).IsEqualTo(Described(BrokenMismatches));
await Assert.That(() => factory.ValidateSchemaAsync()).Throws<InvalidOperationException>();
```

### At start-up

With `Torpor.Hosting`, `TorporOptions.ValidateSchemaOnStart` runs it when the host starts, so a
mismatch fails start-up. It is off by default; the sample turns it on:

```csharp
// samples/Ordering/Ordering.App/Program.cs
builder.Services.AddTorpor(
    services => NpgsqlProvider.Create(services.GetRequiredService<NpgsqlDataSource>()),
    catalog =>
    {
        OrderingMappings.AddTo(catalog);
        Ordering.App.TorporMappings.AddTo(catalog);
    },
    // Compares the mappings with the database when the host starts (ADR-0029); off by default.
    options => options.ValidateSchemaOnStart = true
);
```

- **Migrate first.** The check runs in the `StartingAsync` of a lifecycle service, which, with the
  default sequential start, runs before any hosted service's `StartAsync`. Run the migrations
  before the host starts (the sample runs its script after `Build()` and before `RunAsync()`), or
  in an `IHostedLifecycleService.StartingAsync` registered before `AddTorpor`. Migrations in an
  ordinary hosted service run too late: start-up fails.
- With database routing (`TenantIsolation.Database` or `TenantConnectionProvider`), `AddTorpor`
  refuses the option with an `ArgumentException`: start-up cannot know which routes to validate.
- With the option off, nothing is sent to the database at start-up.

### What is compared

- every mapped table: a schema-qualified one in its schema, an unqualified one through the
  connection's search path, as Torpor's statements find it;
- every mapped column: its type and its nullability, both ways;
- the version column (`int4` or `int8` for a counter, the `xid` system column for `xmin`), the
  tenant column, and the key column a key-owning collection adds to its child's table (by type).
  When the collection's members are a subtype of a hierarchy, only the rows of that subtype write
  the column, so it has to be nullable or have a default. This is deliberately so even if every
  concrete type of the hierarchy is under that subtype. It holds too when another entity of the
  table maps the column, so an application with `ValidateSchemaOnStart` fails to start on
  such a database;
- every element collection's table: its key, tenant and element columns, the key and tenant ones
  `NOT NULL`;
- the join table of each owning many-to-many side: its owner key, target key and tenant columns, a
  shared column once, all `NOT NULL`;
- ADR-0021's native enum types (exactly the mapping's labels) and check constraints (present, on
  the column, listing exactly the values or labels; a flags constraint by presence only);
- columns no mapping writes that are `NOT NULL` without a default: every insert would fail.

**Types** are judged by the type exchanged with the driver: an `int` needs `int4` exactly; a
`string` takes `text`, `varchar(n)`, `bpchar`, `citext` or `name`; a `decimal` any `numeric(p, s)`;
a `uint` an `xid` only (Torpor binds it as `xid`, which an `oid` or `cid` column refuses); a
document exactly `jsonb`; a native enum its own type. A converter's provider type the reader does
not know is not compared.

- **A domain** is compared through its final base type, following nested domains, and the
  domains' `NOT NULL` and `DEFAULT` count as the column's.
- **Nullability and enum check constraints** are compared on tables (and partitioned tables) only:
  PostgreSQL reports the columns of views as nullable, and does not enforce the `NOT NULL` of a
  foreign table.
- **`DateTime` accepts `timestamp` and `timestamptz`.** That tolerance has a cost: Npgsql sends a
  UTC `DateTime` as `timestamptz`, and a `timestamp` column converts it through the session's
  `TimeZone`, so the stored value shifts unless that time zone is UTC. Prefer `timestamptz`.

**Not compared:** indexes, foreign keys, primary and unique constraints, lengths and precision,
defaults (except for the required-column rule), other check constraints, extra tables and extra
optional columns.

### Reading the result

`SchemaValidationException.Mismatches` holds each mismatch (`Kind`, `Table`, `Column`, `Entity`,
`Message`), ordered by table and column. An application that only wants to log catches the
exception and reads them. The kinds (`SchemaMismatchKind`) are `MissingTable`, `MissingColumn`,
`ColumnType`, `ColumnAllowsNull`, `ColumnRejectsNull`, `UnmappedRequiredColumn`, `MissingEnumType`,
`EnumTypeLabels`, `MissingEnumConstraint` and `EnumConstraintValues`.

- It reads `pg_catalog` through one connection of the provider's data source and sends nothing
  else. Building the factory never does it. `NpgsqlProvider.Create` sets the reader
  (`PostgreSqlSchemaReader`).
- Run it on a quiet database: a table dropped while the catalog is read can fail the read.
- The sample's first run with the option found a real mismatch: its script lacked the check
  constraint `factory.EnumDdl()` gives for `Order.Status` (`orders_status_enum_check`). The script
  now adds it.
